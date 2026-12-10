using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.SqlClient;
using System.Data.Common;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>
/// Ejecuta transacciones explícitas de EF Core dentro de la estrategia de ejecución
/// configurada para SQL Server. Esto es obligatorio cuando UseSqlServer habilita
/// EnableRetryOnFailure; de lo contrario EF Core rechaza las transacciones iniciadas
/// directamente por la aplicación antes de ejecutar la primera consulta.
/// </summary>
internal static class SataxisEfTransaction
{
    public static Task ExecuteAsync(
        DbContext db,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        bool retryOperation = true,
        bool preserveTrackingOnConcurrencyFailure = false
    )
    {
        return ExecuteAsync<object?>(
            db,
            async ct =>
            {
                await operation(ct);
                return null;
            },
            cancellationToken,
            isolationLevel,
            retryOperation,
            preserveTrackingOnConcurrencyFailure);
    }

    public static async Task<TResult> ExecuteReadOnlyAsync<TResult>(
        DbContext db,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        IsolationLevel isolationLevel = IsolationLevel.Snapshot,
        bool retryOperation = true)
    {
        // Sólo lectores sin cambios EF. Un fallo de capacidad o cancelación no debe
        // desprender el ReportRun ni el ScheduledJob que pertenecen al llamador.
        if (db.Database.CurrentTransaction is { } existing && existing.GetDbTransaction().IsolationLevel != isolationLevel)
            throw new InvalidOperationException("La lectura del reporte requiere una transacción con el mismo aislamiento que su corte de datos.");
        using var scope = new ReportReadScope();
        return await ExecuteCoreAsync(db, operation, cancellationToken, isolationLevel, retryOperation,
            preserveTrackingOnConcurrencyFailure: false, clearTrackingOnFailure: false);
    }

    public static Task<TResult> ExecuteAsync<TResult>(
        DbContext db,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        bool retryOperation = true,
        bool preserveTrackingOnConcurrencyFailure = false
    ) => ExecuteCoreAsync(db, operation, cancellationToken, isolationLevel, retryOperation,
        preserveTrackingOnConcurrencyFailure, clearTrackingOnFailure: true);

    private static async Task<TResult> ExecuteCoreAsync<TResult>(
        DbContext db,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken,
        IsolationLevel isolationLevel,
        bool retryOperation,
        bool preserveTrackingOnConcurrencyFailure,
        bool clearTrackingOnFailure)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(operation);

        // Una operación gobernada puede formar parte de una transacción exterior
        // ya creada por este mismo runner. En ese caso no debe iniciar una segunda
        // transacción ni una nueva estrategia de reintento: participa de la unidad
        // atómica existente y deja el commit/rollback al propietario exterior.
        if (db.Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var restoreIsolation = db.Database.IsSqlServer() && isolationLevel != IsolationLevel.ReadCommitted;
            var connection = restoreIsolation ? db.Database.GetDbConnection() : null;
            var openedHere = connection is not null && connection.State != ConnectionState.Open;
            if (openedHere) await db.Database.OpenConnectionAsync(cancellationToken);
            Exception? operationError = null;
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(
                    isolationLevel,
                    cancellationToken);
                var committed = false;
                try
                {
                    var result = await operation(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                    return result;
                }
                catch (Exception exception)
                {
                    operationError = exception;
                    if (exception is DbUpdateConcurrencyException concurrency)
                    {
                        try
                        {
                            // Se captura antes del rollback y del Clear. Después ya no es
                            // posible reconstruir con certeza la fila ni sus RowVersion.
                            await DbUpdateConcurrencyDiagnosticCapture.CaptureAndAttachAsync(
                                concurrency,
                                CancellationToken.None);
                        }
                        catch
                        {
                            // El diagnóstico nunca debe ocultar la excepción original.
                        }
                    }

                    var rolledBack = false;
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                        rolledBack = true;
                    }
                    catch
                    {
                        // Se conserva la excepción original; una conexión transitoria puede
                        // impedir también el rollback explícito.
                    }
                    if (clearTrackingOnFailure && (!preserveTrackingOnConcurrencyFailure || !rolledBack || exception is not DbUpdateConcurrencyException))
                        db.ChangeTracker.Clear();
                    if (!retryOperation && exception.GetBaseException() is SqlException sql
                        && sql.Number is not (2601 or 2627))
                    {
                        // El Worker reintenta la operación completa, no el delegado parcial.
                        throw new InvalidOperationException(
                            "La transacción de carga falló. Se debe reintentar la operación completa.", exception);
                    }
                    // Los duplicados permanentes conservan su tipo para que el servicio
                    // pueda informar un conflicto de concurrencia o de unicidad.
                    throw;
                }
                finally
                {
                    try { RegistrationSqlLock.TransactionEnded(db, transaction.TransactionId, committed); }
                    catch { /* Las métricas nunca reemplazan el resultado de la transacción. */ }
                }
            }
            finally
            {
                if (connection is not null)
                {
                    try
                    {
                        if (connection.State == ConnectionState.Open)
                        {
                            await using DbCommand reset = connection.CreateCommand();
                            reset.CommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED";
                            await reset.ExecuteNonQueryAsync(CancellationToken.None);
                        }
                    }
                    catch when (operationError is not null)
                    {
                        // Mantener el error original; cerrar la conexión contaminada.
                        await connection.CloseAsync();
                    }
                    finally
                    {
                        if (openedHere) await db.Database.CloseConnectionAsync();
                    }
                }
            }
        });
    }
}
