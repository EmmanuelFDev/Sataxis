using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private Task<SqlProjectionSelection> RiskProjectionAsync(string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting = false)
    {
        var remediation = code.Equals("REMEDIATION", StringComparison.OrdinalIgnoreCase);
        var windows = remediation
            ? CanonicalRootWindowsAsync(_db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildRemediationRowsAsync(filters, from, to, int.MaxValue, ct, ids), ct)
            : CanonicalRootWindowsAsync(_db.AccessDeviationDetections.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted),
                ids => BuildDeviationRowsAsync(filters, from, to, int.MaxValue, ct, ids), ct);
        var columns = (remediation
            ? "__sort_id __default_date remediacion certificacion campaña campaignName campaign_id campaignId persona legajo cuenta plataforma_tecnica aplicacion rol_permiso estado accion_recomendada resultado evidencia responsable vence creado"
            : "__sort_id __default_date deteccion detectado evidencia_fecha origen resultado_comparacion desvio codigo persona legajo cuenta plataforma_tecnica aplicacion rol permiso rol_permiso tipo_objetivo tipo hallazgo estado severidad descripcion detalle recomendacion vencimiento modificado creado evidencia").Split(' ');
        var ordering = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "sortBy", "sortDir" }) if (filters.TryGetValue(key, out var value)) ordering[key] = value;
        Dictionary<string, string> aggregates;
        if (remediation)
        {
            var done = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Verificada", "Ejecutada", "Cerrada", "Corregido", "Remediado") + " THEN 1 END)";
            var exceptions = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Excepción", "Excepcion") + " OR " + ReportSqlContainsAny("resultado", "Excepción", "Excepcion") + " THEN 1 END)";
            var pending = "COUNT_BIG(*)-" + done + "-" + exceptions;
            aggregates = new()
            {
                ["Remediaciones"] = "COUNT_BIG(*)", ["Pendientes"] = "CASE WHEN " + pending + "<0 THEN 0 ELSE " + pending + " END",
                ["Ejecutadas"] = done, ["Excepciones"] = exceptions,
                ["Con evidencia"] = "COUNT_BIG(CASE WHEN " + ReportSqlValue("evidencia") + "<>N'—' THEN 1 END)", ["Avance"] = "N'0%'"
            };
        }
        else aggregates = new()
        {
            ["Detecciones"] = "COUNT_BIG(*)",
            ["Críticos/Altos"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("severidad", "Crítica", "Critica", "Alta", "Critical", "High") + " THEN 1 END)",
            ["Abiertos"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Abierto", "Open", "Pendiente", "Review") + " THEN 1 END)",
            ["Remediados"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Remediado", "Verificada", "Cerrado", "Closed") + " THEN 1 END)",
            ["Personas"] = "COUNT_BIG(DISTINCT CASE WHEN " + ReportSqlValue("persona") + "<>N'—' AND NOT " + ReportSqlContainsAny("persona", "no identificada", "sin identificar") + " THEN UPPER(persona) COLLATE Latin1_General_100_BIN2+NCHAR(31) END)"
        };
        if (!remediation)
        {
            var selection = DetectionNativeProjection(filters, from, to, aggregates);
            // Los indicadores necesitan tres valores de las filas filtradas.
            // Materializarlos una vez evita expandir todos los joins y CASE
            // otra vez por cada agregado o spool. La página conserva su SQL.
            var summaryTable = ReportSqlName("#DetectionSummary_" + Guid.NewGuid().ToString("N"));
            selection = selection with
            {
                SeparateAggregates = false,
                SummarySql = ProjectionCte(selection) + "SELECT persona,severidad,estado INTO " + summaryTable
                    + " FROM ReportRows; SELECT COUNT_BIG(*) AS [Total]"
                    + string.Concat(aggregates.Select(pair => $",{pair.Value} AS {ReportSqlName(pair.Key)}"))
                    + " FROM " + summaryTable + "; DROP TABLE " + summaryTable + ";"
            };
            return exporting ? PrepareScalarExportKeysAsync(selection, "__detection_id", ct,
                DetectionNativeProjection(filters, from, to, aggregates, isoInstants: true).Source) : Task.FromResult(selection);
        }
        return StageCanonicalProjectionAsync(code, columns, windows, aggregates,
            "TRY_CONVERT(datetimeoffset,__default_date) DESC,__sort_id COLLATE Latin1_General_100_BIN2" + (remediation ? "" : " DESC"), ordering, ct);
    }
}
