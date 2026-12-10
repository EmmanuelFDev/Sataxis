using System.Data;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Common;

namespace SATAxis.Infrastructure.Persistence;

internal static class RegistrationSqlLock
{
    private static readonly ConditionalWeakTable<DbContext, ReservationTiming> Timings = new();

    // Los escritores de resultados pueden coexistir entre sí. La generación de consecuencias
    // toma la misma reserva en exclusivo antes de leer tareas, permisos y vínculos.
    internal static Task EnterAccessResultAsync(DbContext db, CancellationToken ct) =>
        AcquireCoreAsync(db, "SATAxis.ExecutionQueue.ModelRegistration", ct, false, shared: true);

    internal static Task AcquireAsync(DbContext db, string resource, CancellationToken cancellationToken,
        bool retryBeforeBusiness = false) => AcquireCoreAsync(db, resource, cancellationToken, retryBeforeBusiness, shared: false);

    private static async Task AcquireCoreAsync(DbContext db, string resource, CancellationToken cancellationToken,
        bool retryBeforeBusiness, bool shared)
    {
        if (!db.Database.IsSqlServer()) return;
        var watch = Stopwatch.StartNew();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (retryBeforeBusiness) budget.CancelAfter(TimeSpan.FromSeconds(5));
        var attempts = 0;
        try
        {
            while (true)
            {
                budget.Token.ThrowIfCancellationRequested();
                attempts++;
                var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
                var timeout = retryBeforeBusiness ? 1500 : 15000;
                if (shared)
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"EXEC {result} = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = {timeout};", budget.Token);
                else if (resource == "SATAxis.ExecutionQueue.ModelRegistration")
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"EXEC {result} = sys.sp_getapplock @Resource = N'SATAxis.ExecutionQueue.ModelRegistration', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {timeout};", budget.Token);
                else
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"EXEC {result} = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {timeout};", budget.Token);
                var code = result.Value is int value ? value : -999;
                budget.Token.ThrowIfCancellationRequested();
                if (code >= 0)
                {
                    if (db.Database.CurrentTransaction is { } transaction)
                    {
                        if (Timings.TryGetValue(db, out var previous) && previous.TransactionId != transaction.TransactionId)
                            Timings.Remove(db);
                        var timing = Timings.GetValue(db, _ => new ReservationTiming(transaction.TransactionId));
                        timing.GrantedAt.TryAdd(resource, Stopwatch.GetTimestamp());
                    }
                    Logger(db).LogDebug("Reserva obtenida. Recurso: {Resource}; espera: {WaitMs} ms; intentos: {Attempts}; transacción: {TransactionId}.",
                        resource, watch.ElapsedMilliseconds, attempts, db.Database.CurrentTransaction?.TransactionId);
                    return;
                }
                // Sólo la adquisición inicial puede esperar otra vez. Un deadlock exige rollback exterior.
                if (code == -1 && retryBeforeBusiness && attempts < 3)
                {
                    await Task.Delay(Random.Shared.Next(100, 251), budget.Token);
                    continue;
                }
                throw Failure(db, code, resource, attempts, watch.ElapsedMilliseconds, retryBeforeBusiness);
            }
        }
        catch (OperationCanceledException) when (retryBeforeBusiness && !cancellationToken.IsCancellationRequested)
        {
            throw Failure(db, -1, resource, attempts, watch.ElapsedMilliseconds, true);
        }
        catch (SqlException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SqlException) when (retryBeforeBusiness && budget.IsCancellationRequested)
        {
            throw Failure(db, -1, resource, attempts, watch.ElapsedMilliseconds, true);
        }
    }

    internal static void TransactionEnded(DbContext db, Guid transactionId, bool committed)
    {
        if (!Timings.TryGetValue(db, out var timing) || timing.TransactionId != transactionId) return;
        Timings.Remove(db);
        foreach (var reservation in timing.GrantedAt)
        {
            var held = Stopwatch.GetElapsedTime(reservation.Value).TotalMilliseconds;
            Logger(db).Log(held >= 2000 ? LogLevel.Warning : LogLevel.Debug,
                "Reserva liberada al finalizar la transacción. Recurso: {Resource}; retención: {HeldMs} ms; confirmada: {Committed}; transacción: {TransactionId}.",
                reservation.Key, (long)held, committed, transactionId);
        }
    }

    private static RegistrationReservationException Failure(DbContext db, int code, string resource, int attempts, long waited,
        bool beforeBusiness)
    {
        Logger(db).LogWarning("No se obtuvo la reserva. Recurso: {Resource}; resultado SQL: {SqlReturnCode}; espera: {WaitMs} ms; intentos: {Attempts}; transacción: {TransactionId}.",
            resource, code, waited, attempts, db.Database.CurrentTransaction?.TransactionId);
        return new RegistrationReservationException(code, resource, attempts, waited, beforeBusiness);
    }

    private static ILogger Logger(DbContext db) => db.GetService<ILoggerFactory>().CreateLogger("SATAxis.ReservasRegistro");

    private sealed class ReservationTiming(Guid transactionId)
    {
        internal Guid TransactionId { get; } = transactionId;
        internal Dictionary<string, long> GrantedAt { get; } = new(StringComparer.Ordinal);
    }
}
