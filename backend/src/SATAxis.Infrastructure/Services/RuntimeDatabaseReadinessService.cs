using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Verificación runtime de solo lectura/operación. Nunca aplica migraciones,
/// CREATE, ALTER, DROP ni índices: esas acciones pertenecen al DbInstaller.
/// </summary>
public sealed class RuntimeDatabaseReadinessService : IRuntimeDatabaseReadinessService
{
    private readonly SataxisDbContext _db;
    private readonly ILogger<RuntimeDatabaseReadinessService> _logger;

    public RuntimeDatabaseReadinessService(
        SataxisDbContext db,
        ILogger<RuntimeDatabaseReadinessService> logger
    )
    {
        _db = db;
        _logger = logger;
    }

    public Task ValidateWorkerStartupAsync(
        CancellationToken cancellationToken = default
    )
    {
        return ValidateAsync(requireAgileSchema: false, cancellationToken);
    }

    public async Task ValidateTestDataAsync(
        CancellationToken cancellationToken = default
    )
    {
        await ValidateAsync(requireAgileSchema: true, cancellationToken);
    }

    private async Task ValidateAsync(
        bool requireAgileSchema,
        CancellationToken cancellationToken
    )
    {
        var runtimeConnectionString = _db.Database.GetConnectionString();
        try
        {
            // CanConnect oculta la causa, incluida una credencial inválida. La
            // apertura real conserva el código SQL y recibe el plazo del Worker.
            await ValidateCoreObjectsAsync(cancellationToken);
            if (requireAgileSchema)
                await AgileRawSqlStore.EnsureSchemaAsync(_db, cancellationToken);
            await ValidateOperationalPermissionsAsync(cancellationToken);
        }
        catch (SqlException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SqlException error) when (CanWaitForDatabase(error.Errors.Cast<SqlError>().Select(x => x.Number)))
        {
            var state = error.Errors.Cast<SqlError>().Any(x => x.Number == 4060)
                ? await ReadDatabaseStateAsync(runtimeConnectionString, cancellationToken) : null;
            var canWait = await ConfirmAvailabilityAfterStateAsync(
                error.Errors.Cast<SqlError>().Select(x => x.Number), state, async () =>
                {
                    await using var target = new SqlConnection(runtimeConnectionString);
                    await target.OpenAsync(cancellationToken);
                });
            if (!canWait) throw;
            throw new SataxisExecutionException("SQL_DATABASE_TEMPORARILY_UNAVAILABLE",
                "La base SATAxis todavía no está disponible para el proceso runtime.", retryable: true,
                userAction: "Espere la recuperación de SQL; si persiste, revise el estado de la base y su configuración.",
                innerException: error);
        }
    }

    internal static bool CanWaitForDatabase(IEnumerable<int> errorNumbers, string? state = null)
    {
        var numbers = errorNumbers.ToArray();
        if (numbers.Any(x => x is 916 or 229 or 926 or 207 or 208 or 2812)
            || (numbers.Contains(18456) && !numbers.Contains(4060))) return false;
        if (state is "ONLINE" or "OFFLINE" or "SUSPECT" or "EMERGENCY" or "RECOVERY_PENDING") return false;
        return numbers.Any(x => x is 4060 or 921 or 922 or 927
            or -2 or 2 or 20 or 53 or 64 or 121 or 233 or 258
            or 10053 or 10054 or 10060 or 10061 or 11001 or 40197 or 40501 or 40613);
    }

    internal static async Task<bool> ConfirmAvailabilityAfterStateAsync(
        IEnumerable<int> errorNumbers, string? state, Func<Task> verifyTarget)
    {
        var numbers = errorNumbers.ToArray();
        if (state == "ONLINE" && numbers.Contains(4060))
        {
            // La recuperación puede terminar entre el error de apertura y la
            // lectura de master. Confirmar acceso, no declarar inválido el login.
            await verifyTarget();
            return true; // Repetir después el contrato completo, no sólo la conexión.
        }
        return CanWaitForDatabase(numbers, state);
    }

    private async Task<string?> ReadDatabaseStateAsync(string? runtimeConnectionString, CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(runtimeConnectionString);
        var database = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        await using var connection = new SqlConnection(builder.ConnectionString);
        // Mismo login y permisos. Una contraseña inválida conserva su rechazo.
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT state_desc FROM sys.databases WHERE name = @database";
        command.Parameters.Add(new SqlParameter("@database", SqlDbType.NVarChar, 128) { Value = database });
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private async Task ValidateCoreObjectsAsync(
        CancellationToken cancellationToken
    )
    {
        const string sql = @"
SELECT MissingObject
FROM (VALUES
    (N'sataxis.SystemParameter'),
    (N'sataxis.ExecutionQueueItem'),
    (N'sataxis.ExecutionQueueItemLog'),
    (N'sataxis.WorkerNode'),
    (N'sataxis.SysUser')
) required(MissingObject)
WHERE OBJECT_ID(required.MissingObject, N'U') IS NULL;";

        var missing = new List<string>();
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                missing.Add(reader.GetString(0));
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }

        if (missing.Count > 0)
        {
            throw new SataxisExecutionException(
                "SQL_SCHEMA_NOT_READY",
                $"El esquema runtime está incompleto: {string.Join(", ", missing)}.",
                retryable: false,
                userAction: "Ejecute el instalador de SATAxis en modo Conservar base. El DbInstaller reparará el esquema con la cuenta instaladora.");
        }
    }

    private async Task ValidateOperationalPermissionsAsync(
        CancellationToken cancellationToken
    )
    {
        const string sql = @"
SELECT
    HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'CONNECT') AS CanConnect,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'SELECT') AS CanSelect,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'INSERT') AS CanInsert,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'UPDATE') AS CanUpdate,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'DELETE') AS CanDelete,
    HAS_PERMS_BY_NAME(N'sataxis', N'SCHEMA', N'EXECUTE') AS CanExecute,
    HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'CREATE TABLE') AS CanCreateTable,
    HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'ALTER ANY SCHEMA') AS CanAlterSchema;";

        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new SataxisExecutionException(
                    "SQL_RUNTIME_PERMISSION_CHECK_FAILED",
                    "SQL Server no devolvió el diagnóstico de permisos de la identidad runtime.",
                    retryable: false,
                    userAction: "Ejecute el administrador de cuentas de proceso y valide la conexión runtime.");
            }

            var required = new[] { "CanConnect", "CanSelect", "CanInsert", "CanUpdate", "CanDelete", "CanExecute" };
            var missing = required
                .Where(name => reader.IsDBNull(reader.GetOrdinal(name)) || Convert.ToInt32(reader[name]) != 1)
                .ToArray();

            if (missing.Length > 0)
            {
                throw new SataxisExecutionException(
                    "SQL_RUNTIME_DML_PERMISSION_MISSING",
                    $"La identidad runtime no tiene todos los permisos operativos requeridos: {string.Join(", ", missing)}.",
                    retryable: false,
                    userAction: "Ejecute Manage-SATAxisRuntime.ps1. La cuenta requiere SELECT, INSERT, UPDATE, DELETE y EXECUTE sobre el esquema sataxis; no requiere DDL.");
            }

            var hasDdl = Convert.ToInt32(reader["CanCreateTable"]) == 1
                         || Convert.ToInt32(reader["CanAlterSchema"]) == 1;
            if (hasDdl)
            {
                _logger.LogWarning(
                    "La identidad runtime tiene permisos DDL superiores al contrato mínimo. SATAxis no los utiliza; se recomienda retirarlos con la herramienta de cuentas de proceso.");
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }
}
