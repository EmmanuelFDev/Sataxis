using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static bool IsStagedTechnicalList(string code) => code.ToUpperInvariant() is "LIST_TECHNICAL_PLATFORMS" or "LIST_ACCOUNTS"
        or "LIST_TECHNICAL_CONNECTIONS" or "LIST_CONNECTORS";

    private Task<SqlProjectionSelection> TechnicalListProjectionAsync(string code, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        code = code.ToUpperInvariant();
        var windows = code switch
        {
            "LIST_TECHNICAL_PLATFORMS" => CanonicalRootWindowsAsync(_db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildTechnicalPlatformsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_ACCOUNTS" => CanonicalRootWindowsAsync(_db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildAccountsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_TECHNICAL_CONNECTIONS" => CanonicalRootWindowsAsync(_db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildTechnicalConnectionsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_CONNECTORS" => CanonicalRootWindowsAsync(_db.Connectors.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildConnectorsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            _ => throw new ArgumentException("El listado técnico del reporte no está disponible.")
        };
        var columns = (code switch
        {
            "LIST_TECHNICAL_PLATFORMS" => "__sort_id nombre codigo tipo responsable_tecnico responsable_funcional responsable_seguridad criticidad tareas_pendientes estado",
            "LIST_ACCOUNTS" => "__sort_id cuenta legajo plataforma_tecnica tipo dominio persona clasificacion tareas_pendientes estado",
            "LIST_TECHNICAL_CONNECTIONS" => "__sort_id nombre codigo tipo plataforma_tecnica cantidad_conectores tareas_pendientes estado",
            _ => "__sort_id nombre codigo tipo plataforma_tecnica conexion ambiente tareas_pendientes estado"
        }).Split(' ');
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        var sort = (code, requested) switch
        {
            ("LIST_TECHNICAL_PLATFORMS", "technicalownerpersonid" or "responsable_tecnico") => "responsable_tecnico",
            ("LIST_TECHNICAL_PLATFORMS", "functionalownerpersonid" or "responsable_funcional") => "responsable_funcional",
            ("LIST_TECHNICAL_PLATFORMS", "securityownerpersonid" or "responsable_seguridad") => "responsable_seguridad",
            ("LIST_TECHNICAL_PLATFORMS", "criticality" or "criticidad") => "criticidad",
            ("LIST_ACCOUNTS", "technicalplatform" or "plataforma_tecnica") => "plataforma_tecnica",
            ("LIST_ACCOUNTS", "accounttype" or "tipo") => "tipo",
            ("LIST_ACCOUNTS", "domain" or "dominio") => "dominio",
            ("LIST_ACCOUNTS", "person" or "persona") => "persona",
            ("LIST_ACCOUNTS", "isprivileged" or "clasificacion") => "clasificacion",
            ("LIST_ACCOUNTS", "status" or "estado") => "estado",
            ("LIST_ACCOUNTS", _) => "cuenta",
            (_, "type" or "tipo") => "tipo",
            (_, "platform" or "plataforma_tecnica") when code != "LIST_TECHNICAL_PLATFORMS" => "plataforma_tecnica",
            ("LIST_TECHNICAL_CONNECTIONS", "connectorcount" or "cantidad_conectores") => "cantidad_conectores",
            ("LIST_CONNECTORS", "connection" or "conexion") => "conexion",
            ("LIST_CONNECTORS", "environment" or "ambiente") => "ambiente",
            (_, "status" or "estado") => "estado",
            (_, "code" or "codigo") => "codigo",
            _ => "nombre"
        };
        string? key = sort switch
        {
            "criticidad" => "CASE UPPER(" + ReportSqlTrim("criticidad") + ") COLLATE Latin1_General_100_BIN2 WHEN N'LOW' THEN 1 WHEN N'BAJA' THEN 1"
                + " WHEN N'MEDIUM' THEN 2 WHEN N'MEDIA' THEN 2 WHEN N'HIGH' THEN 3 WHEN N'ALTA' THEN 3 WHEN N'CRITICAL' THEN 4 WHEN N'CRÍTICA' THEN 4 WHEN N'CRITICA' THEN 4 ELSE 0 END",
            "clasificacion" => "CASE WHEN clasificacion=N'Privilegiada' THEN 1 ELSE 0 END",
            "cantidad_conectores" => "TRY_CONVERT(bigint,cantidad_conectores)",
            _ => null
        };
        var order = CanonicalListSqlOrder(sort, filters, code == "LIST_ACCOUNTS" ? "cuenta" : "nombre", key, key is null ? null : "1=0");
        return StageCanonicalProjectionAsync(code, columns, windows, DefaultStagedListAggregates(columns), order, new Dictionary<string, string>(), ct);
    }
}
