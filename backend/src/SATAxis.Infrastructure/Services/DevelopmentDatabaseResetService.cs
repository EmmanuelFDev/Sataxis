using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Vacía los datos de negocio y operativos en entornos de desarrollo sin usar DDL,
/// conservando los parámetros del sistema, la empresa base y el administrador activo.
/// </summary>
public sealed class DevelopmentDatabaseResetService : IDevelopmentDatabaseResetService
{
    private static readonly string[] CanonicalSysRoleCodes =
    [
        SysRoleCodes.SuperAdministrator,
        SysRoleCodes.IamAdministrator,
        SysRoleCodes.ApplicationOwner,
        SysRoleCodes.AreaManager,
        SysRoleCodes.Certifier,
        SysRoleCodes.Remediator,
        SysRoleCodes.Auditor,
        SysRoleCodes.ConnectorOperator,
        SysRoleCodes.ReadOnlyUser,
    ];

    private static readonly Dictionary<string, string> ResetSystemParameters =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["DemoDataLoaded"] = "false",
            ["DemoModeEnabled"] = "false",
            ["DemoDataScenarioRevision"] = TestDataScenarioPolicy.ScenarioRevision.ToString(),
            ["TestDataSetIdentifier"] = string.Empty,
            ["DemoDataLoadedAt"] = string.Empty,
            ["DemoDataManifest"] = string.Empty,
            ["ExternalDirectoryTechnicalConnectionId"] = string.Empty,
            ["ActiveDirectoryAuthentication"] = "false",
        };

    private readonly SataxisDbContext _db;
    private readonly IDemoDataService _demo;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DevelopmentDatabaseResetService> _logger;

    public DevelopmentDatabaseResetService(
        SataxisDbContext db,
        IDemoDataService demo,
        IPasswordHasher passwordHasher,
        IConfiguration configuration,
        ILogger<DevelopmentDatabaseResetService> logger)
    {
        _db = db;
        _demo = demo;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<DevelopmentDatabaseResetResultDto> ResetDatabaseAsync(
        Guid? preserveSysUserPublicId,
        CancellationToken cancellationToken = default)
    {
        var hasRunningJobs = await _db.ExecutionQueueItems
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(
                item => !item.IsDeleted && item.Status == ExecutionQueueStatuses.Running,
                cancellationToken);

        if (hasRunningJobs)
        {
            throw new InvalidOperationException(
                "No se puede vaciar la base de datos mientras hay trabajos en ejecución en el Worker. Esperá a que finalicen o pausá el Worker e intentá nuevamente.");
        }

        var isSqlServer = _db.Database.IsSqlServer();
        var preservedEntityTypes = new[]
        {
            typeof(SystemParameter),
            typeof(Company),
            typeof(SysRole),
            typeof(SysUser),
            typeof(SysUserRole),
        };

        var preservedTables = preservedEntityTypes
            .Select(type => ResolveTableKey(_db.Model.FindEntityType(type)))
            .Where(key => key is not null)
            .Select(key => key!)
            .ToHashSet(TableKey.Comparer);

        var allTableMetadata = BuildTableMetadata(_db.Model);
        var wipeTables = allTableMetadata.Keys
            .Where(key => !preservedTables.Contains(key))
            .ToHashSet(TableKey.Comparer);

        var (orderedWipeTables, cyclicWipeTables) = SortTablesChildrenFirst(wipeTables, allTableMetadata);

        var tablesCleared = 0;
        var rowsDeleted = 0;

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var connection = _db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }
        var dbTransaction = transaction.GetDbTransaction();

        // 1. Limpiar FKs anulables de tablas preservadas que apunten a tablas a vaciar o a SysUser.
        var sysUserTable = ResolveTableKey(_db.Model.FindEntityType(typeof(SysUser)));
        foreach (var preservedTable in preservedTables)
        {
            if (!allTableMetadata.TryGetValue(preservedTable, out var meta)) continue;
            var nullableColumnsToClear = meta.ForeignKeys
                .Where(fk => fk.IsNullable && (wipeTables.Contains(fk.PrincipalTable) || (sysUserTable is not null && TableKey.Comparer.Equals(fk.PrincipalTable, sysUserTable))))
                .SelectMany(fk => fk.Columns)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (nullableColumnsToClear.Length > 0)
            {
                await ClearColumnsAsync(connection, dbTransaction, preservedTable, nullableColumnsToClear, isSqlServer, cancellationToken);
            }
        }

        // SQL Server valida también los CHECK durante los UPDATE preparatorios. Las tablas que
        // se vaciarán completas pueden suspender sus restricciones dentro de esta transacción;
        // se reactivan y verifican una vez vacías. Otros proveedores conservan la limpieza
        // explícita de FKs anulables para respetar sus capacidades transaccionales.
        if (isSqlServer)
        {
            foreach (var table in orderedWipeTables)
            {
                await SetConstraintsEnabledAsync(connection, dbTransaction, table, enabled: false, cancellationToken);
            }
        }
        else
        {
            // 2. Limpiar FKs auto-referenciadas anulables y FKs anulables en ciclos antes de borrar.
            foreach (var table in orderedWipeTables)
            {
                var meta = allTableMetadata[table];
                var isCyclic = cyclicWipeTables.Contains(table);
                var nullableColumnsToClear = meta.ForeignKeys
                    .Where(fk => fk.IsNullable && (TableKey.Comparer.Equals(fk.PrincipalTable, table) || (isCyclic && cyclicWipeTables.Contains(fk.PrincipalTable))))
                    .SelectMany(fk => fk.Columns)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (nullableColumnsToClear.Length > 0)
                {
                    await ClearColumnsAsync(connection, dbTransaction, table, nullableColumnsToClear, isSqlServer, cancellationToken);
                }
            }
        }

        // 3. Borrar todas las tablas de negocio y operación en orden topológico (hijas -> padres).
        foreach (var table in orderedWipeTables)
        {
            var deleted = await DeleteAllRowsAsync(connection, dbTransaction, table, isSqlServer, cancellationToken);
            tablesCleared += 1;
            rowsDeleted += deleted;
        }

        if (isSqlServer)
        {
            foreach (var table in orderedWipeTables)
            {
                await SetConstraintsEnabledAsync(connection, dbTransaction, table, enabled: true, cancellationToken);
            }
        }

        // 4. Limpiar selectivamente tablas preservadas (conservar usuario admin activo, roles base y empresa base).
        var seedAdminUsername = (_configuration["SATAxis:SeedAdmin:Username"]
            ?? Environment.GetEnvironmentVariable("SATAXIS_SEED_ADMIN_USERNAME")
            ?? "superadmin").Trim();

        var keptUserIds = await _db.SysUsers
            .IgnoreQueryFilters()
            .Where(user =>
                (preserveSysUserPublicId.HasValue && user.PublicId == preserveSysUserPublicId.Value)
                || user.Username == seedAdminUsername)
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);

        var canonicalRoleIds = await _db.SysRoles
            .IgnoreQueryFilters()
            .Where(role => !role.IsDeleted && CanonicalSysRoleCodes.Contains(role.Code))
            .Select(role => role.Id)
            .ToListAsync(cancellationToken);

        rowsDeleted += await _db.SysUserRoles
            .IgnoreQueryFilters()
            .Where(link => !keptUserIds.Contains(link.SysUserId) || !canonicalRoleIds.Contains(link.SysRoleId))
            .ExecuteDeleteAsync(cancellationToken);

        rowsDeleted += await _db.SysUsers
            .IgnoreQueryFilters()
            .Where(user => !keptUserIds.Contains(user.Id))
            .ExecuteDeleteAsync(cancellationToken);

        rowsDeleted += await _db.SysRoles
            .IgnoreQueryFilters()
            .Where(role => !canonicalRoleIds.Contains(role.Id))
            .ExecuteDeleteAsync(cancellationToken);

        rowsDeleted += await _db.Companies
            .IgnoreQueryFilters()
            .Where(company => company.PublicId != DefaultCompanyDefinition.PublicId)
            .ExecuteDeleteAsync(cancellationToken);

        // 5. Restablecer únicamente los parámetros de estado de datos de prueba y vínculo AD.
        var parametersToReset = await _db.SystemParameters
            .IgnoreQueryFilters()
            .Where(param => !param.IsDeleted && ResetSystemParameters.Keys.Contains(param.Key))
            .ToListAsync(cancellationToken);

        foreach (var param in parametersToReset)
        {
            if (ResetSystemParameters.TryGetValue(param.Key, out var resetValue))
            {
                param.Value = resetValue;
            }
        }
        await _db.SaveChangesAsync(cancellationToken);

        // 6. Garantizar la empresa base y volver a aplicar SeedData (roles, grupos y parámetros base).
        _db.ChangeTracker.Clear();
        var defaultCompanyExists = await _db.Companies
            .IgnoreQueryFilters()
            .AnyAsync(company => company.PublicId == DefaultCompanyDefinition.PublicId, cancellationToken);
        if (!defaultCompanyExists)
        {
            _db.Companies.Add(new Company
            {
                PublicId = DefaultCompanyDefinition.PublicId,
                Code = DefaultCompanyDefinition.Code,
                Name = DefaultCompanyDefinition.Name,
                LegalName = DefaultCompanyDefinition.LegalName,
                TaxId = DefaultCompanyDefinition.TaxId,
                Description = DefaultCompanyDefinition.Description,
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        await SeedData.InitializeAsync(_db, _passwordHasher, _configuration, _logger, cancellationToken);

        // 7. Garantizar que el usuario autenticado que solicitó el vaciado conserve SUPER_ADMIN.
        if (preserveSysUserPublicId.HasValue)
        {
            var preservedUser = await _db.SysUsers
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(user => user.PublicId == preserveSysUserPublicId.Value, cancellationToken);
            var superAdminRole = await _db.SysRoles
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(role => !role.IsDeleted && role.Code == SysRoleCodes.SuperAdministrator, cancellationToken);

            if (preservedUser is not null && superAdminRole is not null)
            {
                if (preservedUser.IsDeleted || !preservedUser.IsActive)
                {
                    preservedUser.IsDeleted = false;
                    preservedUser.IsActive = true;
                }

                var hasSuperAdmin = await _db.SysUserRoles
                    .IgnoreQueryFilters()
                    .AnyAsync(link => !link.IsDeleted && link.SysUserId == preservedUser.Id && link.SysRoleId == superAdminRole.Id, cancellationToken);

                if (!hasSuperAdmin)
                {
                    _db.SysUserRoles.Add(new SysUserRole
                    {
                        SysUserId = preservedUser.Id,
                        SysRoleId = superAdminRole.Id,
                    });
                }

                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);

        _logger.LogWarning(
            "Vaciado de base de datos de desarrollo completado: {TablesCleared} tablas vaciadas, {RowsDeleted} filas eliminadas.",
            tablesCleared,
            rowsDeleted);

        var status = await _demo.GetStatusAsync(cancellationToken);
        return new DevelopmentDatabaseResetResultDto(tablesCleared, rowsDeleted, status);
    }

    private sealed record TableKey(string? Schema, string Name)
    {
        public static readonly IEqualityComparer<TableKey> Comparer = new TableKeyComparer();

        public string Quote(bool isSqlServer)
        {
            return string.IsNullOrWhiteSpace(Schema)
                ? QuoteIdentifier(Name, isSqlServer)
                : $"{QuoteIdentifier(Schema, isSqlServer)}.{QuoteIdentifier(Name, isSqlServer)}";
        }

        private sealed class TableKeyComparer : IEqualityComparer<TableKey>
        {
            public bool Equals(TableKey? x, TableKey? y) =>
                x is not null && y is not null
                && string.Equals(x.Schema ?? string.Empty, y.Schema ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode(TableKey obj) =>
                HashCode.Combine(
                    (obj.Schema ?? string.Empty).ToUpperInvariant(),
                    obj.Name.ToUpperInvariant());
        }
    }

    private sealed record ForeignKeyEdge(TableKey PrincipalTable, IReadOnlyList<string> Columns, bool IsNullable);

    private sealed class TableMetadata
    {
        public List<ForeignKeyEdge> ForeignKeys { get; } = [];
    }

    private static TableKey? ResolveTableKey(IEntityType? entityType)
    {
        if (entityType is null) return null;
        var tableName = entityType.GetTableName();
        if (string.IsNullOrWhiteSpace(tableName)) return null;
        return new TableKey(entityType.GetSchema(), tableName);
    }

    private static Dictionary<TableKey, TableMetadata> BuildTableMetadata(IModel model)
    {
        var map = new Dictionary<TableKey, TableMetadata>(TableKey.Comparer);

        foreach (var entityType in model.GetEntityTypes())
        {
            var tableKey = ResolveTableKey(entityType);
            if (tableKey is null) continue;

            if (!map.TryGetValue(tableKey, out var meta))
            {
                meta = new TableMetadata();
                map[tableKey] = meta;
            }

            var storeObject = StoreObjectIdentifier.Table(tableKey.Name, tableKey.Schema);
            foreach (var fk in entityType.GetForeignKeys())
            {
                var principalKey = ResolveTableKey(fk.PrincipalEntityType);
                if (principalKey is null) continue;

                var columns = fk.Properties
                    .Select(prop => prop.GetColumnName(storeObject))
                    .Where(col => !string.IsNullOrWhiteSpace(col))
                    .Select(col => col!)
                    .ToArray();

                if (columns.Length == 0) continue;

                // Una FK compuesta deja de aplicarse cuando cualquiera de sus columnas admite NULL.
                // Exigir que todas fueran anulables impedía romper ciclos válidos, por ejemplo
                // SecurityMatrix <-> SecurityMatrixVersion, antes de vaciar las tablas.
                var isNullable = IsOptionalForeignKey(fk);
                meta.ForeignKeys.Add(new ForeignKeyEdge(principalKey, columns, isNullable));
            }
        }

        return map;
    }

    internal static bool IsOptionalForeignKey(IForeignKey foreignKey) =>
        foreignKey.Properties.Any(property => property.IsNullable);

    private static (List<TableKey> Ordered, HashSet<TableKey> Cyclic) SortTablesChildrenFirst(
        HashSet<TableKey> tables,
        Dictionary<TableKey, TableMetadata> metadata)
    {
        // Si A tiene FK -> B (ambas en tables, A != B), A debe borrarse ANTES que B (arista A -> B).
        var outgoing = tables.ToDictionary(t => t, _ => new HashSet<TableKey>(TableKey.Comparer), TableKey.Comparer);
        var inDegree = tables.ToDictionary(t => t, _ => 0, TableKey.Comparer);

        foreach (var child in tables)
        {
            foreach (var fk in metadata[child].ForeignKeys)
            {
                var parent = fk.PrincipalTable;
                if (!tables.Contains(parent) || TableKey.Comparer.Equals(child, parent)) continue;
                if (outgoing[child].Add(parent))
                {
                    inDegree[parent] += 1;
                }
            }
        }

        var queue = new Queue<TableKey>(
            inDegree.Where(kvp => kvp.Value == 0)
                .Select(kvp => kvp.Key)
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase));

        var ordered = new List<TableKey>(tables.Count);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            ordered.Add(current);

            foreach (var parent in outgoing[current])
            {
                inDegree[parent] -= 1;
                if (inDegree[parent] == 0)
                {
                    queue.Enqueue(parent);
                }
            }
        }

        var cyclic = new HashSet<TableKey>(TableKey.Comparer);
        if (ordered.Count < tables.Count)
        {
            var visited = ordered.ToHashSet(TableKey.Comparer);
            foreach (var remaining in tables.Where(t => !visited.Contains(t)).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            {
                cyclic.Add(remaining);
                ordered.Add(remaining);
            }
        }

        return (ordered, cyclic);
    }

    private static string QuoteIdentifier(string identifier, bool isSqlServer) =>
        isSqlServer
            ? $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]"
            : $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static async Task ClearColumnsAsync(
        DbConnection connection,
        DbTransaction transaction,
        TableKey table,
        IReadOnlyList<string> columns,
        bool isSqlServer,
        CancellationToken cancellationToken)
    {
        var assignments = string.Join(", ", columns.Select(col => $"{QuoteIdentifier(col, isSqlServer)} = NULL"));
        var condition = string.Join(" OR ", columns.Select(col => $"{QuoteIdentifier(col, isSqlServer)} IS NOT NULL"));

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"UPDATE {table.Quote(isSqlServer)} SET {assignments} WHERE {condition};";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> DeleteAllRowsAsync(
        DbConnection connection,
        DbTransaction transaction,
        TableKey table,
        bool isSqlServer,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {table.Quote(isSqlServer)};";
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task SetConstraintsEnabledAsync(
        DbConnection connection,
        DbTransaction transaction,
        TableKey table,
        bool enabled,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = enabled
            ? $"ALTER TABLE {table.Quote(isSqlServer: true)} WITH CHECK CHECK CONSTRAINT ALL;"
            : $"ALTER TABLE {table.Quote(isSqlServer: true)} NOCHECK CONSTRAINT ALL;";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
