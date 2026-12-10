using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static bool IsStagedSecurityList(string code) => code.ToUpperInvariant() is "LIST_SYS_USERS" or "LIST_SYS_GROUPS" or "LIST_SYS_ROLES";

    private IAsyncEnumerable<List<Dictionary<string, string>>> CanonicalRootWindowsAsync<TEntity>(IQueryable<TEntity> source,
        Func<long[], Task<List<Dictionary<string, string>>>> read, CancellationToken ct,
        long maximumBatchBytes = 16L * 1024 * 1024) where TEntity : BaseEntity
        => CanonicalKeyWindowsAsync(source.Select(row => row.Id), read, ct, maximumBatchBytes);

    private async IAsyncEnumerable<List<Dictionary<string, string>>> CanonicalKeyWindowsAsync(IQueryable<long> source,
        Func<long[], Task<List<Dictionary<string, string>>>> read, [EnumeratorCancellation] CancellationToken ct,
        long maximumBatchBytes = 16L * 1024 * 1024, int maximumWindowSize = 100, bool recompileWindowQuery = false)
    {
        long cursor = 0;
        var windowLimit = Math.Clamp(maximumWindowSize, 1, 4096);
        var windowSize = windowLimit;
        while (true)
        {
            using var budget = ReportReadBudget.BeginForWindow(maximumBatchBytes);
            var window = source.Where(id => id > cursor).OrderBy(id => id).Take(windowSize);
            long[] ids;
            if (recompileWindowQuery && _db.Database.IsSqlServer())
            {
                // El plan de la primera ventana (cursor cero) puede conservar un
                // Scan que vuelve a leer todo el prefijo en ventanas posteriores.
                // Recompilar sólo esta selección permite elegir el rango actual.
                await using var template = window.CreateDbCommand();
                var parameters = template.Parameters.Cast<System.Data.Common.DbParameter>()
                    .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value is DBNull ? null : parameter.Value);
                await using var command = ProjectionCommand(template.CommandText.TrimEnd().TrimEnd(';') + " OPTION(RECOMPILE);", parameters);
                command.CommandTimeout = template.CommandTimeout;
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                var keys = new List<long>(windowSize);
                while (await reader.ReadAsync(ct)) keys.Add(reader.GetInt64(0));
                ids = keys.ToArray();
            }
            else ids = await window.ToArrayAsync(ct);
            if (ids.Length == 0) yield break;
            List<Dictionary<string, string>> rows;
            try
            {
                rows = await read(ids);
                // Las celdas generadas también pueden ser más anchas que sus
                // fuentes SQL. Reducir antes de entregar la ventana al escritor.
                if (windowSize > 1 && rows.Sum(row => row.Values.Sum(value => (long)value.Length)) > 8_388_608)
                {
                    windowSize = Math.Max(1, windowSize / 2);
                    continue;
                }
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && windowSize > 1)
            {
                // No se escribió todavía ninguna fila de esta ventana. Releer
                // menos raíces conserva el corte Snapshot y evita rechazar un
                // conjunto de filas válidas sólo por su ancho combinado.
                windowSize = Math.Max(1, windowSize / 2);
                continue;
            }
            yield return rows;
            cursor = ids[^1];
            if (budget.HasSpareCapacity) windowSize = Math.Min(windowLimit, windowSize * 2);
        }
    }

    private Task<SqlProjectionSelection> SecurityListProjectionAsync(string code, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        code = code.ToUpperInvariant();
        IAsyncEnumerable<List<Dictionary<string, string>>> windows = code switch
        {
            "LIST_SYS_USERS" => CanonicalRootWindowsAsync(_db.SysUsers.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildSysUsersListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_SYS_GROUPS" => CanonicalRootWindowsAsync(_db.SysGroups.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildSysGroupsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_SYS_ROLES" => CanonicalRootWindowsAsync(_db.SysRoles.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildSysRolesListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            _ => throw new ArgumentException("El listado de seguridad del reporte no está disponible.")
        };
        var columns = (code switch
        {
            "LIST_SYS_USERS" => "__sort_id nombre usuario email roles_asignados tipo tareas_pendientes estado",
            "LIST_SYS_GROUPS" => "__sort_id nombre codigo origen creado modificado __sort_creado __sort_modificado tareas_pendientes estado",
            _ => "__sort_id nombre codigo tipo asignaciones tareas_pendientes estado"
        }).Split(' ');
        // Conservar los alias y las alternativas del listado canónico. Su segundo
        // desempate es Nombre y luego el ID numérico, incluso al ordenar por Estado.
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        var sort = (code, requested) switch
        {
            ("LIST_SYS_USERS", "email" or "correo") => "email",
            ("LIST_SYS_USERS", "usertype" or "tipo") => "tipo",
            ("LIST_SYS_GROUPS", "groupsource" or "origen") => "origen",
            ("LIST_SYS_GROUPS", "createdat" or "creado") => "creado",
            ("LIST_SYS_GROUPS", "updatedat" or "modificado") => "modificado",
            ("LIST_SYS_ROLES", "code" or "codigo") => "codigo",
            (_, "status" or "estado") => "estado",
            _ => "nombre"
        };
        var aggregates = new Dictionary<string, string>
        {
            ["Filas"] = "COUNT_BIG(*)", ["Identidades"] = "CAST(0 AS bigint)", ["Cuentas"] = "CAST(0 AS bigint)",
            ["Privilegiadas"] = "CAST(0 AS bigint)", ["Plataformas Técnicas"] = "CAST(0 AS bigint)"
        };
        var tieOrder = $"CASE WHEN NULLIF({ReportSqlTrim("nombre")},N'') IS NULL THEN 1 ELSE 0 END,"
            + ReportSqlTrim("nombre") + " COLLATE Modern_Spanish_100_CI_AI,TRY_CONVERT(bigint,__sort_id)";
        var text = ReportSqlTrim(ReportSqlName(sort));
        var key = sort is "creado" or "modificado" ? $"TRY_CONVERT(datetimeoffset,{ReportSqlName("__sort_" + sort)})"
            : text + " COLLATE Modern_Spanish_100_CI_AI";
        var missing = $"NULLIF({text},N'') IS NULL" + (sort is "email" or "origen" ? $" OR {text}=N'—'" : "");
        var direction = filters.GetValueOrDefault("sortDir", "asc").Equals("desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var order = $"CASE WHEN {missing} THEN 1 ELSE 0 END,{key} {direction},"
            + (sort == "nombre" ? "TRY_CONVERT(bigint,__sort_id)" : tieOrder);
        return StageCanonicalProjectionAsync(code, columns, windows, aggregates, order, new Dictionary<string, string>(), ct);
    }
}
