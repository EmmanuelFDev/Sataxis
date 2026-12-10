using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private Task<SqlProjectionSelection> ApplicationsProjectionAsync(IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        var source = _db.BusinessApplications.AsNoTracking();
        var status = OptionalReportFilter(filters, "status") ?? OptionalReportFilter(filters, "statusFilter") ?? OptionalReportFilter(filters, "estado");
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            status = status.Equals("active", StringComparison.OrdinalIgnoreCase) ? "Active" : status.Equals("inactive", StringComparison.OrdinalIgnoreCase) ? "Inactive" : status;
            source = source.Where(app => app.Status == status);
        }
        var search = OptionalReportFilter(filters, "search")?.Trim();
        if (!string.IsNullOrWhiteSpace(search)) source = source.Where(app => app.Code.Contains(search) || app.Name.Contains(search));
        var processFilter = OptionalReportFilter(filters, "businessProcessId") ?? OptionalReportFilter(filters, "proceso_negocio");
        if (Guid.TryParse(processFilter, out var processId) && processId != Guid.Empty)
            source = source.Where(app => _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().Any(link => !link.IsDeleted
                && link.BusinessApplicationId == app.Id && _db.BusinessProcesses.IgnoreQueryFilters().Any(process => process.Id == link.BusinessProcessId
                    && process.PublicId == processId && !process.IsDeleted)));
        var columns = "__sort_id nombre codigo procesos_negocio criticidad tareas_pendientes estado __sort_governance __sort_estado __sort_criticidad __sort_criticidad_known __sort_criticidad_empty".Split(' ');
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var sort = ApplicationListSortField(OptionalReportFilter(filters, "sortBy") ?? "");
        var order = sort switch
        {
            "code" => "codigo COLLATE DATABASE_DEFAULT " + direction,
            "status" => "__sort_estado COLLATE DATABASE_DEFAULT " + direction,
            "criticality" => "TRY_CONVERT(int,__sort_criticidad_empty),TRY_CONVERT(int,__sort_criticidad_known) DESC,__sort_criticidad COLLATE DATABASE_DEFAULT " + direction,
            "governance" => "CASE WHEN __sort_governance=N'' THEN 1 ELSE 0 END,__sort_governance COLLATE Modern_Spanish_100_CI_AS " + direction + ",nombre COLLATE Modern_Spanish_100_CI_AS",
            _ => "CASE WHEN nombre=N'' THEN 1 ELSE 0 END,nombre COLLATE DATABASE_DEFAULT " + direction
                + ",CASE WHEN codigo=N'' THEN 1 ELSE 0 END,codigo COLLATE DATABASE_DEFAULT " + direction
        };
        order += ",TRY_CONVERT(bigint,__sort_id)";
        return StageCanonicalProjectionAsync("LIST_APPLICATIONS", columns, CanonicalRootWindowsAsync(source,
            ids => ApplicationWindowRowsAsync(ids, ct), ct), DefaultStagedListAggregates(columns), order, new Dictionary<string, string>(), ct);
    }

    private async Task<List<Dictionary<string, string>>> ApplicationWindowRowsAsync(long[] ids, CancellationToken ct)
    {
        var management = _businessApplicationManagement ?? throw new InvalidOperationException("La consulta canónica de Aplicaciones no está disponible para el reporte.");
        var apps = await _db.BusinessApplications.AsNoTracking().Where(app => ids.Contains(app.Id)).ToListAsync(ct);
        await management.HydratePublicIdentifiersAsync(apps, ct);
        var processIds = apps.SelectMany(app => app.BusinessProcessPublicIds).Distinct().ToArray();
        var processes = await _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters().Where(process => !process.IsDeleted && processIds.Contains(process.PublicId))
            .ToDictionaryAsync(process => process.PublicId, process => process.Name, ct);
        var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(BusinessApplication), apps.ToDictionary(app => app.Id, app => app.PublicId), ct);
        return apps.Select(app =>
        {
            var operations = summaries.GetValueOrDefault(app.Id);
            var level = CatalogLevelDisplayOrdering.SortValues(app.Criticality);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["__sort_id"] = app.Id.ToString(CultureInfo.InvariantCulture), ["nombre"] = app.Name, ["codigo"] = app.Code,
                ["procesos_negocio"] = string.Join(" · ", app.BusinessProcessPublicIds.Select(id => processes.GetValueOrDefault(id)).Where(name => !string.IsNullOrWhiteSpace(name))),
                ["criticidad"] = SeverityLabel(app.Criticality), ["estado"] = StatusLabel(app.Status),
                ["tareas_pendientes"] = operations is null ? "" : string.Join("\u001F", operations.Select(GovernedOperationPresentation.Label).Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.OrdinalIgnoreCase)),
                ["__sort_governance"] = GovernedOperationPresentation.Label(operations?.FirstOrDefault()),
                ["__sort_estado"] = app.Status == "Active" ? "Activo" : "Inactivo",
                ["__sort_criticidad"] = level.Label, ["__sort_criticidad_known"] = level.Known ? "1" : "0", ["__sort_criticidad_empty"] = level.Empty ? "1" : "0"
            };
        }).ToList();
    }
}
