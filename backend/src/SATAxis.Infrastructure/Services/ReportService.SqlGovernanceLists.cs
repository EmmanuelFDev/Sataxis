using SATAxis.Infrastructure.Operations;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static bool IsStagedGovernanceList(string code) => code.ToUpperInvariant() is
        "LIST_CERTIFICATION_CAMPAIGNS" or "LIST_CERTIFICATION_RUNS" or "LIST_ACCESS_DEVIATIONS" or "LIST_ACCESS_POLICY_EXCEPTIONS"
        or "LIST_ACTION_GOVERNANCE_POLICIES" or "LIST_ACCESS_GOVERNANCE_POLICIES" or "LIST_ACCESS_REMEDIATION_TASKS";

    private static string ReportSqlCriticalityRank(string field) => "CASE UPPER(" + ReportSqlTrim(ReportSqlName(field))
        + ") COLLATE Latin1_General_100_BIN2 WHEN N'LOW' THEN 1 WHEN N'BAJA' THEN 1 WHEN N'MEDIUM' THEN 2 WHEN N'MEDIA' THEN 2"
        + " WHEN N'HIGH' THEN 3 WHEN N'ALTA' THEN 3 WHEN N'CRITICAL' THEN 4 WHEN N'CRÍTICA' THEN 4 WHEN N'CRITICA' THEN 4 ELSE 0 END";

    private Task<SqlProjectionSelection> GovernanceListProjectionAsync(string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting = false)
    {
        code = code.ToUpperInvariant();
        // El buscador heredado incluye la Descripción, que no es una columna
        // visible. Hasta traducir su semántica exacta conserva el constructor.
        if (code == "LIST_ACCESS_DEVIATIONS" && string.IsNullOrWhiteSpace(OptionalReportFilter(filters, "search")))
        {
            var selection = DeviationListNativeProjection(filters);
            return exporting ? PrepareScalarExportKeysAsync(selection, "__deviation_id", ct,
                DeviationListNativeProjection(filters, isoInstants: true).Source) : Task.FromResult(selection);
        }
        var windows = code switch
        {
            "LIST_CERTIFICATION_CAMPAIGNS" => CanonicalRootWindowsAsync(_db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildCertificationCampaignsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_CERTIFICATION_RUNS" => CanonicalRootWindowsAsync(_db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildCertificationRunsListRowsAsync(filters, from, to, int.MaxValue, ct, ids), ct),
            "LIST_ACCESS_DEVIATIONS" => CanonicalRootWindowsAsync(_db.AccessDeviations.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildAccessDeviationsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_ACCESS_POLICY_EXCEPTIONS" => CanonicalRootWindowsAsync(_db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildAccessPolicyExceptionsListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_ACTION_GOVERNANCE_POLICIES" => CanonicalRootWindowsAsync(AvailableProductQueries.Policies(_db.ActionGovernancePolicies.AsNoTracking().IgnoreQueryFilters()).Where(row => !row.IsDeleted),
                ids => BuildActionGovernancePoliciesListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_ACCESS_GOVERNANCE_POLICIES" => CanonicalRootWindowsAsync(_db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildAccessGovernancePoliciesListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            "LIST_ACCESS_REMEDIATION_TASKS" => CanonicalRootWindowsAsync(_db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildAccessRemediationTasksListRowsAsync(filters, int.MaxValue, ct, ids), ct),
            _ => throw new ArgumentException("El listado de Gobierno del reporte no está disponible.")
        };
        var columns = (code switch
        {
            "LIST_CERTIFICATION_CAMPAIGNS" => "__sort_id nombre codigo tipo modo_ejecucion creado modificado __sort_creado __sort_modificado tareas_pendientes estado",
            "LIST_CERTIFICATION_RUNS" => "__sort_id campaña codigo_campaña run_id modo_ejecucion inicio_ejecucion fin_ejecucion __sort_inicio_ejecucion __sort_fin_ejecucion items_evaluados desvios_detectados estado",
            "LIST_ACCESS_DEVIATIONS" => "__sort_id deteccion tipo persona cuenta plataforma_tecnica aplicacion acceso criticidad detectado __sort_detectado estado",
            "LIST_ACCESS_POLICY_EXCEPTIONS" => "__sort_id persona cuenta justificacion vencimiento creado __sort_vencimiento __sort_creado estado",
            "LIST_ACTION_GOVERNANCE_POLICIES" => "__sort_id nombre codigo entidad operacion modo_ejecucion requisitos __sort_requisitos tareas_pendientes estado",
            "LIST_ACCESS_REMEDIATION_TASKS" => "__sort_id operacion numero_tarea persona cuenta aplicacion acceso creado vencimiento ejecutada verificada __sort_creado __sort_vencimiento __sort_ejecutada __sort_verificada tareas_pendientes estado",
            _ => "__sort_id nombre codigo alcance requisitos __sort_requisitos otorgamiento revocacion creado modificado __sort_creado __sort_modificado criticidad tareas_pendientes estado"
        }).Split(' ');
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        var sort = (code, requested) switch
        {
            ("LIST_CERTIFICATION_CAMPAIGNS", "code" or "codigo") => "codigo",
            ("LIST_CERTIFICATION_CAMPAIGNS", "type" or "tipo") => "tipo",
            ("LIST_CERTIFICATION_CAMPAIGNS", "mode" or "modo_ejecucion") => "modo_ejecucion",
            ("LIST_ACTION_GOVERNANCE_POLICIES", "entitytype" or "entidad") => "entidad",
            ("LIST_ACTION_GOVERNANCE_POLICIES", "operationtype" or "operacion") => "operacion",
            ("LIST_ACTION_GOVERNANCE_POLICIES", "executionmode" or "modo_ejecucion") => "modo_ejecucion",
            ("LIST_ACTION_GOVERNANCE_POLICIES" or "LIST_ACCESS_GOVERNANCE_POLICIES", "requiredapprovalcount" or "requisitos") => "__sort_requisitos",
            ("LIST_ACCESS_GOVERNANCE_POLICIES", "minimumcriticality" or "criticidad") => "criticidad",
            ("LIST_CERTIFICATION_RUNS", "campaignname" or "campaña") => "campaña",
            ("LIST_CERTIFICATION_RUNS", "finishedat" or "fin_ejecucion") => "fin_ejecucion",
            ("LIST_CERTIFICATION_RUNS", "evaluatedcount" or "items_evaluados") => "items_evaluados",
            ("LIST_CERTIFICATION_RUNS", "deviationscount" or "desvios_detectados") => "desvios_detectados",
            ("LIST_ACCESS_DEVIATIONS", "severity" or "criticidad") => "criticidad",
            ("LIST_ACCESS_DEVIATIONS", "person" or "persona") => "persona",
            ("LIST_ACCESS_DEVIATIONS", "type" or "tipo") => "tipo",
            ("LIST_ACCESS_REMEDIATION_TASKS", "remediationtype" or "operacion") => "operacion",
            ("LIST_ACCESS_REMEDIATION_TASKS", "person" or "persona") => "persona",
            ("LIST_ACCESS_REMEDIATION_TASKS", "application" or "aplicacion") => "aplicacion",
            ("LIST_ACCESS_REMEDIATION_TASKS", "duedate" or "vencimiento") => "vencimiento",
            ("LIST_ACCESS_REMEDIATION_TASKS", "executedat" or "ejecutada") => "ejecutada",
            ("LIST_ACCESS_REMEDIATION_TASKS", "verifiedat" or "verificada") => "verificada",
            ("LIST_ACCESS_POLICY_EXCEPTIONS", "expiresat" or "vencimiento") => "vencimiento",
            ("LIST_ACCESS_POLICY_EXCEPTIONS", "justification" or "justificacion") => "justificacion",
            (_, "createdat" or "creado") when columns.Contains("creado") => "creado",
            (_, "updatedat" or "modificado") when columns.Contains("modificado") => "modificado",
            (_, "status" or "estado") => "estado",
            ("LIST_CERTIFICATION_RUNS", _) => "inicio_ejecucion",
            ("LIST_ACCESS_DEVIATIONS", _) => "detectado",
            ("LIST_ACCESS_POLICY_EXCEPTIONS", _) => "creado",
            ("LIST_ACCESS_REMEDIATION_TASKS", _) => "creado",
            _ => "nombre"
        };
        var nameTie = columns.Contains("nombre");
        var requestedDirection = OptionalReportFilter(filters, "sortDir");
        var descending = nameTie ? string.Equals(requestedDirection, "desc", StringComparison.OrdinalIgnoreCase)
            : !string.Equals(requestedDirection, "asc", StringComparison.OrdinalIgnoreCase);
        var direction = descending ? "desc" : "asc";
        var ordering = new Dictionary<string, string> { ["sortDir"] = direction };
        var instant = columns.Contains("__sort_" + sort);
        var numeric = sort is "__sort_requisitos" or "items_evaluados" or "desvios_detectados";
        var key = instant ? "TRY_CONVERT(datetimeoffset," + ReportSqlName("__sort_" + sort) + ")"
            : numeric ? "TRY_CONVERT(bigint," + ReportSqlName(sort) + ")"
            : sort == "criticidad" ? ReportSqlCriticalityRank(sort) : null;
        var missing = instant ? "NULLIF(" + ReportSqlName("__sort_" + sort) + ",N'') IS NULL" : numeric || sort == "criticidad" ? "1=0" : null;
        var order = nameTie ? CanonicalListSqlOrder(sort, ordering, "nombre", key, missing)
            : (missing == "1=0" ? "" : "CASE WHEN " + (missing ?? "NULLIF(" + ReportSqlTrim(ReportSqlName(sort)) + ",N'') IS NULL") + " THEN 1 ELSE 0 END,")
                + (key ?? ReportSqlTrim(ReportSqlName(sort)) + " COLLATE Modern_Spanish_100_CI_AI") + " " + direction + ",TRY_CONVERT(bigint,__sort_id)";
        var aggregates = DefaultStagedListAggregates(columns);
        if (code is "LIST_CERTIFICATION_CAMPAIGNS" or "LIST_CERTIFICATION_RUNS")
        {
            // Conservar los indicadores vigentes de estos listados, aunque sus
            // filas no representan resultados individuales de certificación.
            aggregates = new Dictionary<string, string>
            {
                ["Ítems revisados"] = "COUNT_BIG(*)", ["Sin desvíos"] = "CAST(0 AS bigint)", ["Con desvío"] = "COUNT_BIG(*)",
                ["No evaluables"] = "CAST(0 AS bigint)", ["% sin desvíos"] = "N'0%'", ["Personas"] = "CAST(0 AS bigint)",
                ["Remediaciones"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Remediada", "Remediado", "Verificada", "Cerrada", "Excepción", "Excepcion") + " THEN 1 END)"
            };
        }
        else if (code == "LIST_ACCESS_DEVIATIONS")
        {
            // El indicador anterior consulta 'severidad'; este listado tiene
            // 'criticidad'. Cambiar ese indicador corresponde a otra corrección.
            aggregates = new Dictionary<string, string>
            {
                ["Detecciones"] = "COUNT_BIG(*)", ["Críticos/Altos"] = "CAST(0 AS bigint)",
                ["Abiertos"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Abierto", "Open", "Pendiente", "Review") + " THEN 1 END)",
                ["Remediados"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Remediado", "Verificada", "Cerrado", "Closed") + " THEN 1 END)",
                ["Personas"] = "COUNT_BIG(DISTINCT CASE WHEN persona<>N'—' AND NOT " + ReportSqlContainsAny("persona", "no identificada", "sin identificar") + " THEN UPPER(persona) COLLATE Latin1_General_100_BIN2+NCHAR(31) END)"
            };
        }
        else if (code == "LIST_ACCESS_REMEDIATION_TASKS")
        {
            var done = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Verificada", "Ejecutada", "Cerrada", "Corregido", "Remediado") + " THEN 1 END)";
            var exceptions = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Excepción", "Excepcion") + " THEN 1 END)";
            var pending = "COUNT_BIG(*)-" + done + "-" + exceptions;
            aggregates = new Dictionary<string, string>
            {
                ["Remediaciones"] = "COUNT_BIG(*)", ["Pendientes"] = "CASE WHEN " + pending + "<0 THEN 0 ELSE " + pending + " END",
                ["Ejecutadas"] = done, ["Excepciones"] = exceptions, ["Con evidencia"] = "CAST(0 AS bigint)", ["Avance"] = "N'0%'"
            };
        }
        var columnFilters = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
            || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return StageCanonicalProjectionAsync(code, columns, windows, aggregates, order, columnFilters, ct);
    }
}
