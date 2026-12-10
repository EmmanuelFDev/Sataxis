using System.Globalization;
using System.Runtime.CompilerServices;
using SATAxis.Application.Agile;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<SqlProjectionSelection> AgileOverviewProjectionAsync(IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        var columns = "__sort_id __kind __kind_order __raw_status __parent_name __parent_key __source_ordinal __root_bucket nombre codigo tipo tareas_pendientes estado".Split(' ');
        var stage = await StageCanonicalProjectionAsync("LIST_AGILE_OVERVIEW", columns, AgileOverviewWindowsAsync(filters, ct),
            DefaultStagedListAggregates(columns), "__sort_id", new Dictionary<string, string>(), ct);
        try
        {
            var table = stage.TemporaryTable ?? throw new InvalidOperationException("No se pudo preparar la vista general Agile.");
            var kind = OptionalReportFilter(filters, "kind") ?? OptionalReportFilter(filters, "tipo");
            var sort = AgileOverviewListSortField(OptionalReportFilter(filters, "sortBy") ?? "");
            var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
            string Order(string alias)
            {
                var prefix = alias.Length == 0 ? "" : alias + ".";
                var name = "UPPER(" + prefix + "nombre) COLLATE Latin1_General_100_BIN2";
                var primary = sort == "kind" ? "TRY_CONVERT(int," + prefix + "__kind_order)" : sort == "status"
                    ? "UPPER(" + prefix + "__raw_status) COLLATE Latin1_General_100_BIN2" : name;
                return primary + " " + direction + (sort == "name" ? "" : "," + name)
                    + ",UPPER(" + prefix + "__sort_id) COLLATE Latin1_General_100_BIN2";
            }
            var sql = "UPDATE " + table + " SET __name_hash=CAST(HASHBYTES('SHA2_256',CONVERT(varbinary(max),UPPER(nombre) COLLATE Latin1_General_100_BIN2)) AS binary(32));"
                + ";WITH FirstTribe AS (SELECT __sort_id,nombre,__name_hash,ROW_NUMBER() OVER(PARTITION BY __name_hash,"
                + "UPPER(nombre) COLLATE Latin1_General_100_BIN2+NCHAR(31) ORDER BY TRY_CONVERT(bigint,__source_ordinal)) AS ordinal FROM " + table + " WHERE __kind=N'Tribe') "
                + "UPDATE child SET __parent_key=parent.__sort_id FROM " + table + " child JOIN FirstTribe parent ON parent.ordinal=1"
                + " AND parent.__name_hash=CAST(HASHBYTES('SHA2_256',CONVERT(varbinary(max),UPPER(child.__parent_name) COLLATE Latin1_General_100_BIN2)) AS binary(32))"
                + " AND UPPER(parent.nombre) COLLATE Latin1_General_100_BIN2+NCHAR(31)=UPPER(child.__parent_name) COLLATE Latin1_General_100_BIN2+NCHAR(31) WHERE child.__kind=N'Squad';";
            if (!string.IsNullOrWhiteSpace(kind))
            {
                var canonicalKind = AgileStructureKinds.All.FirstOrDefault(value => value.Equals(kind, StringComparison.OrdinalIgnoreCase));
                sql += canonicalKind is null ? "DELETE FROM " + table + ";"
                    : "DELETE FROM " + table + " WHERE __kind<>" + ReportSqlLiteral(canonicalKind)
                        + (canonicalKind == AgileStructureKinds.Tribe ? " AND NOT(__kind=N'Squad' AND NULLIF(__parent_key,N'') IS NOT NULL)" : "") + ";";
            }
            // El contrato anterior pagina cien raíces y devuelve sus descendientes
            // en el orden global del grupo. Conservar esa secuencia al aplanarlo.
            sql += ";WITH Roots AS (SELECT node.__sort_id,(ROW_NUMBER() OVER(ORDER BY " + Order("node") + ")-1)/100 AS bucket FROM " + table
                + " node LEFT JOIN " + table + " parent ON parent.__sort_id=node.__parent_key WHERE parent.__sort_id IS NULL)"
                + " UPDATE node SET __root_bucket=CONVERT(nvarchar(32),roots.bucket) FROM " + table + " node JOIN Roots roots ON roots.__sort_id=node.__sort_id;"
                + " UPDATE child SET __root_bucket=parent.__root_bucket FROM " + table + " child JOIN " + table
                + " parent ON parent.__sort_id=child.__parent_key WHERE NULLIF(child.__root_bucket,N'') IS NULL;";
            await using (var command = ProjectionCommand(sql, new Dictionary<string, object?>())) await command.ExecuteNonQueryAsync(ct);
            var order = "TRY_CONVERT(bigint,__root_bucket)," + Order("");
            return stage with { Order = order, Source = stage.Source with { DefaultOrder = order } };
        }
        catch { await stage.DisposeAsync(); throw; }
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> AgileOverviewWindowsAsync(IReadOnlyDictionary<string, string> filters,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var agile = _agileEnterprise ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");
        long ordinal = 0;
        foreach (var kind in AgileStructureKinds.All)
        {
            for (var page = 1; ; page++)
            {
                using var budget = ReportReadBudget.Begin();
                var result = await agile.SearchStructuresAsync(kind, OptionalReportFilter(filters, "search"), page, 100, ct, status: NormalizeAgileStatusFilter(filters));
                if (result.Items.Count == 0) break;
                yield return result.Items.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = $"{item.Kind}:{item.Id}", ["__kind"] = item.Kind,
                    ["__kind_order"] = AgileStructureKinds.HierarchyOrder(item.Kind).ToString(CultureInfo.InvariantCulture),
                    ["__raw_status"] = item.Status, ["__parent_name"] = item.Kind == AgileStructureKinds.Squad ? item.ParentName : "",
                    ["__parent_key"] = "", ["__root_bucket"] = "", ["__source_ordinal"] = (++ordinal).ToString(CultureInfo.InvariantCulture),
                    ["nombre"] = item.Name, ["codigo"] = item.Code, ["tipo"] = AgileStructureLabel(item.Kind),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations), ["estado"] = StatusLabel(item.Status)
                }).ToList();
                if ((long)page * result.PageSize >= result.Total) break;
            }
        }
    }
}
