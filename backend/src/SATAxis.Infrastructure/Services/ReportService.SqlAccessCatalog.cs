using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private Task<SqlProjectionSelection> AccessCatalogProjectionAsync(string code, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        var roles = code.Equals("LIST_TECHNICAL_ROLES", StringComparison.OrdinalIgnoreCase);
        var windows = roles
            ? CanonicalRootWindowsAsync(_db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildTechnicalAccessCatalogListRowsAsync(true, filters, int.MaxValue, ct, ids), ct)
            : CanonicalRootWindowsAsync(_db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildTechnicalAccessCatalogListRowsAsync(false, filters, int.MaxValue, ct, ids), ct);
        var columns = "__sort_id __order_id nombre codigo plataforma_tecnica aplicacion conector criticidad tareas_pendientes estado __sort_platform __sort_platform_null __sort_application __sort_application_null __sort_connector __sort_connector_null __sort_status __sort_criticality __sort_governance".Split(' ');
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        var field = requested switch
        {
            "technicalplatformname" => "__sort_platform", "applicationname" => "__sort_application", "connectorname" => "__sort_connector",
            "criticality" => "__sort_criticality", "status" => "__sort_status", "governance" => "__sort_governance", _ => "nombre"
        };
        var key = field is "__sort_platform" or "__sort_application" or "__sort_connector"
            ? "CASE WHEN " + ReportSqlName(field + "_null") + "=N'1' THEN NULL ELSE " + ReportSqlName(field) + " END" : ReportSqlName(field);
        var governance = field == "__sort_governance";
        var collation = governance ? "Modern_Spanish_100_CI_AS" : "DATABASE_DEFAULT";
        var order = (governance ? "CASE WHEN DATALENGTH(__sort_governance)=0 THEN 1 ELSE 0 END," : "")
            + key + " COLLATE " + collation + " " + direction
            + (field == "nombre" ? "" : ",nombre COLLATE " + collation) + ",TRY_CONVERT(bigint,__order_id)";
        return StageCanonicalProjectionAsync(code, columns, windows, DefaultStagedListAggregates(columns), order, new Dictionary<string, string>(), ct);
    }
}
