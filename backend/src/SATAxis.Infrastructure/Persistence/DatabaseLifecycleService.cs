using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>
/// Único componente autorizado a crear, migrar o recrear el esquema
/// SATAxis. API, Worker y DB Installer solamente invocan este puerto.
/// </summary>
public sealed class DatabaseLifecycleService : IDatabaseLifecycleService, IPlatformInitializationService
{
    private const string ConsolidatedMigrationSuffix = "_SchemaChange001";

    private readonly SataxisDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DatabaseLifecycleService> _logger;

    public DatabaseLifecycleService(
        SataxisDbContext db,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        ILogger<DatabaseLifecycleService> logger
    )
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _logger = logger;
    }

    public Task<bool> CanConnectAsync(
        CancellationToken cancellationToken = default
    )
    {
        return _db.Database.CanConnectAsync(cancellationToken);
    }

    public async Task InitializeAsync(
        CancellationToken cancellationToken = default
    )
    {
        // API y Worker operan con identidad runtime y nunca deben aplicar DDL.
        // El instalador ejecuta EnsureSchema/RecreateSchema mediante SATAxis.DbInstaller
        // antes de iniciar los procesos runtime.
        if (!await _db.Database.CanConnectAsync(cancellationToken))
        {
            throw new SataxisExecutionException(
                "SQL_CONNECTION_UNAVAILABLE",
                "SATAxis no pudo conectarse a la base configurada.",
                retryable: true,
                userAction: "Valide la credencial runtime y la disponibilidad de SQL Server.");
        }

        await ValidateRequiredSchemaAsync(cancellationToken);

        await SeedData.InitializeAsync(_db, _passwordHasher, _configuration, _logger, cancellationToken);
    }

    public async Task EnsureSchemaAsync(
        CancellationToken cancellationToken = default
    )
    {
        var canConnect = await _db.Database.CanConnectAsync(cancellationToken);
        if (canConnect && await CountUserTablesAsync(cancellationToken) > 0)
        {
            if (!await TableExistsAsync("__EFMigrationsHistory", cancellationToken))
            {
                throw new InvalidOperationException(
                    "Se detectó una base no vacía sin historial EF. Se interrumpió la actualización para conservar los datos.");
            }

            var appliedMigrations = await _db.Database
                .GetAppliedMigrationsAsync(cancellationToken);
            if (!appliedMigrations.Any(x =>
                    x.EndsWith(ConsolidatedMigrationSuffix, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    "Se detectó una base creada por el historial anterior a SchemaChange001. " +
                    "La instalación consolidada no soporta actualizar instalaciones legacy.");
            }
            var applied = appliedMigrations.ToArray();
            if (!applied.SequenceEqual(_db.Database.GetMigrations().Take(applied.Length), StringComparer.Ordinal))
            {
                throw new InvalidOperationException("El historial de migraciones no coincide con este paquete. Se conservó la base.");
            }
        }

        _logger.LogInformation("Aplicando las migraciones pendientes de SATAxis sin eliminar la base.");
        await ExecuteWithRetryAsync(
            () => _db.Database.MigrateAsync(cancellationToken),
            "actualización incremental del esquema",
            cancellationToken);

        if (!(await _db.Database.GetAppliedMigrationsAsync(cancellationToken))
            .SequenceEqual(_db.Database.GetMigrations(), StringComparer.Ordinal))
            throw new InvalidOperationException("La instalación no completó la cadena de migraciones de SATAxis.");
        await EnsureReportSnapshotIsolationAsync(cancellationToken);
        await ValidateRequiredSchemaAsync(cancellationToken);
    }

    public async Task RecreateSchemaAsync(
        CancellationToken cancellationToken = default
    )
    {
        _logger.LogWarning("Recreación explícita: se eliminará la base y se aplicarán todas las migraciones.");
        await _db.Database.EnsureDeletedAsync(cancellationToken);
        await ExecuteWithRetryAsync(
            () => _db.Database.MigrateAsync(cancellationToken),
            "recreación mediante la cadena de migraciones",
            cancellationToken);
        await EnsureReportSnapshotIsolationAsync(cancellationToken);
        await ValidateRequiredSchemaAsync(cancellationToken);
    }

    private async Task EnsureReportSnapshotIsolationAsync(CancellationToken cancellationToken)
    {
        if (!_db.Database.IsSqlServer()) return;
        // Se ejecuta con la identidad DDL del instalador y fuera de la migración.
        // Las lecturas de reportes fijan un corte sin bloquear el heartbeat del Worker.
        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            IF (SELECT snapshot_isolation_state FROM sys.databases WHERE database_id=DB_ID()) <> 1
                ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;
            """, cancellationToken);
    }

    private async Task ValidateRequiredSchemaAsync(CancellationToken cancellationToken)
    {
        var expected = _db.Model.GetEntityTypes()
            .Where(x => x.GetTableName() is not null)
            .Select(x => (x.GetSchema() ?? SataxisDbContext.DefaultSchema) + "." + x.GetTableName())
            .ToHashSet(StringComparer.Ordinal);
        var expectedColumns = _db.Model.GetRelationalModel().Tables
            .SelectMany(table => table.Columns.Select(column => (
                Table: (table.Schema ?? SataxisDbContext.DefaultSchema) + "." + table.Name,
                Column: column.Name)))
            .ToHashSet();
        var missingFunctions = new List<string>();
        var missingIndexes = _db.Model.GetRelationalModel().Tables
            .SelectMany(t => t.Indexes.Select(i => $"{t.Schema ?? SataxisDbContext.DefaultSchema}.{t.Name}.{i.Name}"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT s.name + N'.' + t.name, c.name FROM sys.tables t "
                + "INNER JOIN sys.schemas s ON s.schema_id = t.schema_id "
                + "INNER JOIN sys.columns c ON c.object_id = t.object_id WHERE t.is_ms_shipped = 0";
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    var tableName = reader.GetString(0);
                    expected.Remove(tableName);
                    expectedColumns.Remove((tableName, reader.GetString(1)));
                }
            }
            command.CommandText = """
                SELECT s.name + N'.' + t.name + N'.' + i.name
                FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id
                JOIN sys.schemas s ON s.schema_id=t.schema_id
                WHERE i.name IS NOT NULL AND i.is_disabled=0 AND i.is_hypothetical=0
                """;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken)) missingIndexes.Remove(reader.GetString(0));
            }
            command.CommandText = """
                SELECT required.[Name]
                FROM (VALUES (N'sataxis.OrganizationUnitDescendants'),
                    (N'sataxis.TechnicalRolesByDestination')) required([Name])
                WHERE OBJECT_ID(required.[Name], N'TF') IS NULL
                    AND OBJECT_ID(required.[Name], N'IF') IS NULL
                ORDER BY required.[Name];
                """;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                    missingFunctions.Add(reader.GetString(0));
            }
        }
        finally
        {
            if (shouldClose) await connection.CloseAsync();
        }

        // Las columnas de una tabla ausente no se repiten en el diagnóstico.
        var missingColumns = expectedColumns
            .Where(column => !expected.Contains(column.Table))
            .Select(column => column.Table + "." + column.Column)
            .OrderBy(column => column, StringComparer.Ordinal)
            .ToArray();
        if (expected.Count > 0 || missingColumns.Length > 0 || missingFunctions.Count > 0 || missingIndexes.Count > 0)
        {
            var missing = new List<string>();
            if (missingIndexes.Count > 0)
                missing.Add("Faltan índices o están deshabilitados: " + string.Join(", ", missingIndexes.Order().Take(20)) + ".");
            if (expected.Count > 0)
                missing.Add("Faltan tablas: " + string.Join(", ", expected.OrderBy(x => x, StringComparer.Ordinal)) + ".");
            if (missingColumns.Length > 0)
                missing.Add("Faltan columnas: " + string.Join(", ", missingColumns) + ".");
            if (missingFunctions.Count > 0)
                missing.Add("Faltan funciones: " + string.Join(", ", missingFunctions) + ".");
            throw new SataxisExecutionException(
                "SQL_SCHEMA_NOT_READY",
                "El esquema SATAxis está incompleto para esta versión. " + string.Join(" ", missing),
                retryable: false,
                userAction: "Compruebe el historial de migraciones y los objetos indicados. "
                    + "No se modificó ni reparó automáticamente el objeto faltante durante la validación.");
        }
    }

    public async Task<int> CountUserTablesAsync(
        CancellationToken cancellationToken = default
    )
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"SELECT COUNT(*)
FROM sys.tables t
INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
WHERE t.is_ms_shipped = 0
  AND s.name IN (N'sataxis', N'demo')";
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<bool> TableExistsAsync(
        string tableName,
        CancellationToken cancellationToken
    )
    {
        var connection = _db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT CASE WHEN OBJECT_ID(@TableName, N'U') IS NULL THEN 0 ELSE 1 END";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@TableName";
            parameter.Value = SataxisDbContext.DefaultSchema + "." + tableName;
            command.Parameters.Add(parameter);
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task ExecuteWithRetryAsync(
        Func<Task> operation,
        string operationName,
        CancellationToken cancellationToken
    )
    {
        const int maxAttempts = 20;
        Exception? last = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await operation();
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts
                && ex is not Microsoft.Data.SqlClient.SqlException { Number: 51001 })
            {
                last = ex;
                _logger.LogWarning(ex, "Fallo transitorio durante {Operation}. Intento {Attempt}/{MaxAttempts}.", operationName, attempt, maxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
        }

        throw new InvalidOperationException($"No se pudieron completar {operationName} después de {maxAttempts} intentos.", last);
    }
}
