using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class AgileRawSqlStore
{
    public static async Task EnsureSchemaAsync(
        SataxisDbContext db,
        CancellationToken cancellationToken
    )
    {
        const string validationSql = @"
SELECT CONCAT(v.TableName, CASE WHEN v.ColumnName IS NULL THEN N'' ELSE N'.' + v.ColumnName END) AS MissingObject
FROM (VALUES
    (N'sataxis.AgileTribe', N'Id'),
    (N'sataxis.AgileTribe', N'Code'),
    (N'sataxis.AgileTribe', N'Name'),
    (N'sataxis.AgileTribe', N'IsDeleted'),
    (N'sataxis.AgileSquad', N'Id'),
    (N'sataxis.AgileSquad', N'TribeId'),
    (N'sataxis.AgileSquad', N'Code'),
    (N'sataxis.AgileSquad', N'Name'),
    (N'sataxis.AgileSquad', N'IsDeleted'),
    (N'sataxis.AgileChapter', N'Id'),
    (N'sataxis.AgileChapter', N'Code'),
    (N'sataxis.AgileChapter', N'Name'),
    (N'sataxis.AgileChapter', N'IsDeleted'),
    (N'sataxis.AgileGuild', N'Id'),
    (N'sataxis.AgileGuild', N'Code'),
    (N'sataxis.AgileGuild', N'Name'),
    (N'sataxis.AgileGuild', N'IsDeleted'),
    (N'sataxis.AgileRole', N'Id'),
    (N'sataxis.AgileRole', N'Code'),
    (N'sataxis.AgileRole', N'Name'),
    (N'sataxis.AgileRole', N'ValidFrom'),
    (N'sataxis.AgileRole', N'ValidTo'),
    (N'sataxis.AgileRole', N'IsDeleted'),
    (N'sataxis.AgileStructureRoleTechnicalRole', N'Id'),
    (N'sataxis.AgileStructureRoleTechnicalRole', N'AgileStructureRoleConfigurationId'),
    (N'sataxis.AgileStructureRoleTechnicalRole', N'TechnicalRoleId'),
    (N'sataxis.AgileStructureRoleTechnicalPermission', N'Id'),
    (N'sataxis.AgileStructureRoleTechnicalPermission', N'AgileStructureRoleConfigurationId'),
    (N'sataxis.AgileStructureRoleTechnicalPermission', N'TechnicalPermissionId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'Id'),
    (N'sataxis.AgileStructureRoleConfiguration', N'StructureType'),
    (N'sataxis.AgileStructureRoleConfiguration', N'StructureId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'TribeId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'SquadId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'ChapterId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'GuildId'),
    (N'sataxis.AgileStructureRoleConfiguration', N'AgileRoleId'),
    (N'sataxis.PersonAgileRoleAssignment', N'Id'),
    (N'sataxis.PersonAgileRoleAssignment', N'PersonId'),
    (N'sataxis.PersonAgileRoleAssignment', N'TribeId'),
    (N'sataxis.PersonAgileRoleAssignment', N'SquadId'),
    (N'sataxis.PersonAgileRoleAssignment', N'AgileRoleId'),
    (N'sataxis.PersonAgileRoleAssignment', N'Status'),
    (N'sataxis.PersonAgileRoleAssignment', N'IsDeleted')
) v(TableName, ColumnName)
WHERE OBJECT_ID(v.TableName, N'U') IS NULL
   OR COL_LENGTH(v.TableName, v.ColumnName) IS NULL
ORDER BY v.TableName, v.ColumnName;";

        var missing = await QueryAsync(db, validationSql, cancellationToken);
        if (missing.Count == 0)
        {
            return;
        }

        var names = missing
            .Select(row => Convert.ToString(row.GetValueOrDefault("MissingObject")) ?? string.Empty)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToArray();

        throw new SataxisExecutionException(
            "SQL_SCHEMA_NOT_READY",
            $"El esquema Agile de SATAxis no está preparado. Objetos faltantes: {string.Join(", ", names)}.",
            retryable: false,
            userAction: "Ejecute el instalador de SATAxis en modo Conservar base. El instalador crea o repara estas tablas con la cuenta DDL; API y Worker no requieren CREATE TABLE.");
    }

    public static async Task<int> CountAsync(
        SataxisDbContext db,
        string tableName,
        CancellationToken cancellationToken
    )
    {
        await EnsureSchemaAsync(db, cancellationToken);
        return await ScalarIntAsync(db, "SELECT COUNT(1) FROM sataxis." + SafeTable(tableName) + " WHERE IsDeleted = 0", cancellationToken);
    }

    public static async Task<int> CountWhereAsync(
        SataxisDbContext db,
        string tableName,
        string where,
        CancellationToken cancellationToken
    )
    {
        await EnsureSchemaAsync(db, cancellationToken);
        return await ScalarIntAsync(db, "SELECT COUNT(1) FROM sataxis." + SafeTable(tableName) + " WHERE IsDeleted = 0 AND " + where, cancellationToken);
    }

    public static async Task<int> CountDistinctAsync(
        SataxisDbContext db,
        string tableName,
        string columnName,
        string where,
        CancellationToken cancellationToken
    )
    {
        await EnsureSchemaAsync(db, cancellationToken);
        return await ScalarIntAsync(db, "SELECT COUNT(DISTINCT " + SafeColumn(columnName) + ") FROM sataxis." + SafeTable(tableName) + " WHERE IsDeleted = 0 AND " + where, cancellationToken);
    }

    public static async Task<int> SumAsync(
        SataxisDbContext db,
        string tableName,
        string columnName,
        string where,
        CancellationToken cancellationToken
    )
    {
        await EnsureSchemaAsync(db, cancellationToken);
        return await ScalarIntAsync(db, "SELECT ISNULL(SUM(" + SafeColumn(columnName) + "),0) FROM sataxis." + SafeTable(tableName) + " WHERE IsDeleted = 0 AND " + where, cancellationToken);
    }
    public static async Task<List<Dictionary<string, object?>>> QueryAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters = null
    )
    {
        // The Agile catalog is stored in SQL tables managed by DbInstaller.
        // Unit/integration tests may use EF Core InMemory; that provider has no
        // relational connection and therefore contributes no Agile SQL facts.
        if (!db.Database.IsRelational())
        {
            return new List<Dictionary<string, object?>>();
        }

        var connection = db.Database.GetDbConnection();
        await OpenAsync(connection, cancellationToken);
        using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        if (parameters is not null)
        {
            foreach (var p in parameters)
        {
            Add(command, p.Key, p.Value);
        }
        }
        var rows = new List<Dictionary<string, object?>>();
        using var reader = await ReportReadBudget.ExecuteReaderAsync(command, cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i);
            }
            rows.Add(row);
        }
        return rows;
    }
    public static async Task ExecuteAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters = null
    )
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        if (db.Database.CurrentTransaction is not null)
        {
            await ExecuteCoreAsync(db, sql, cancellationToken, parameters);
            return;
        }

        await SataxisEfTransaction.ExecuteAsync(
            db,
            innerCt => ExecuteCoreAsync(db, sql, innerCt, parameters),
            cancellationToken);
    }

    private static async Task ExecuteCoreAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters
    )
    {
        var connection = db.Database.GetDbConnection();
        await OpenAsync(connection, cancellationToken);
        using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        if (parameters is not null)
        {
            foreach (var p in parameters)
        {
            Add(command, p.Key, p.Value);
        }
        }
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> ScalarIntAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters = null
    )
    {
        return Convert.ToInt32(await ScalarAsync(db, sql, cancellationToken, parameters) ?? 0);
    }

    public static async Task<long> ScalarLongAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters = null
    )
    {
        return Convert.ToInt64(await ScalarAsync(db, sql, cancellationToken, parameters) ?? 0L);
    }

    private static async Task<object?> ScalarAsync(
        SataxisDbContext db,
        string sql,
        CancellationToken cancellationToken,
        Dictionary<string, object?>? parameters = null
    )
    {
        if (!db.Database.IsRelational())
        {
            return 0;
        }

        var connection = db.Database.GetDbConnection();
        await OpenAsync(connection, cancellationToken);
        using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        if (parameters is not null)
        {
            foreach (var p in parameters)
        {
            Add(command, p.Key, p.Value);
        }
        }
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is DBNull ? null : result;
    }

    private static async Task OpenAsync(
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }
    }

    private static void Add(
        DbCommand command,
        string name,
        object? value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static string SafeTable(
        string tableName
    )
    {
        return tableName switch
    {
        "AgileTribes" => "AgileTribe",
        "AgileSquads" => "AgileSquad",
        "AgileChapters" => "AgileChapter",
        "AgileGuilds" => "AgileGuild",
        "AgileRoles" => "AgileRole",
        "PersonAgileRoleAssignments" => "PersonAgileRoleAssignment",
        _ => throw new InvalidOperationException("Tabla agile no permitida.")
    };
    }

    private static string SafeColumn(
        string columnName
    )
    {
        return columnName switch
    {
        "PersonId" => "PersonId",
        "DerivedTechnicalPermissionCount" => "DerivedTechnicalPermissionCount",
        "UnexpectedTechnicalPermissionCount" => "UnexpectedTechnicalPermissionCount",
        "SoDConflictCount" => "SoDConflictCount",
        _ => throw new InvalidOperationException("Columna agile no permitida.")
    };
    }
}
