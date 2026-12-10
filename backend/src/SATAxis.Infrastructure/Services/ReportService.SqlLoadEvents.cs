using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record ReportLoadWindow(long[] BatchIds, long[] RunIds, long[] AuditIds);
    private static readonly string[] LoadEventProjectionColumns = ("__sort_id fecha tipo_carga origen conector accion archivo estado resultado "
        + "filas_totales filas_validas filas_error advertencias usuario mensaje codigo correlacion_tecnica").Split(' ');

    private Task<SqlProjectionSelection> LoadEventsProjectionAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        if (filters.TryGetValue("sortBy", out var sortBy) && !string.IsNullOrWhiteSpace(sortBy)) ReportRowOrdering.EnsureSortable("LOAD_EVENTS", sortBy.Trim());
        var aggregates = new Dictionary<string, string>
        {
            ["Eventos de carga"] = "COUNT_BIG(*)",
            ["Completados"] = "COUNT_BIG(CASE WHEN " + SqlPositiveReportValue("resultado") + " THEN 1 END)",
            ["Con error"] = "COUNT_BIG(CASE WHEN " + SqlNegativeReportValue("resultado") + " THEN 1 END)",
            ["Filas/registros"] = "COALESCE(SUM(COALESCE(TRY_CONVERT(bigint,filas_totales),0)),0)",
            ["Advertencias"] = "COALESCE(SUM(COALESCE(TRY_CONVERT(bigint,advertencias),0)),0)"
        };
        return StageCanonicalProjectionAsync("LOAD_EVENTS", LoadEventProjectionColumns, LoadEventWindowsAsync(filters, from, to, ct), aggregates,
            "TRY_CONVERT(datetimeoffset,fecha) DESC,[__sort_id] COLLATE Latin1_General_100_BIN2", filters, ct, maximumBatchRows: 1000);
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> LoadEventWindowsAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken ct)
    {
        var batches = _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted);
        if (from.HasValue) batches = batches.Where(row => row.CreatedAt >= from.Value);
        if (to.HasValue) batches = batches.Where(row => row.CreatedAt <= to.Value);
        var runs = _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted);
        if (from.HasValue) runs = runs.Where(row => row.StartedAt >= from.Value);
        if (to.HasValue) runs = runs.Where(row => row.StartedAt <= to.Value);
        var audits = _db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted);
        if (from.HasValue) audits = audits.Where(row => row.Timestamp >= from.Value);
        if (to.HasValue) audits = audits.Where(row => row.Timestamp <= to.Value);
        // Prefiltro conservador: SQL descarta la auditoría ajena a cargas antes
        // de transferir ventanas. El constructor canónico vuelve a comprobar
        // OrdinalIgnoreCase: UPPER SQL puede admitir candidatos Unicode extra.
        // La comparación binaria evita el coste de LIKE lingüístico por cada
        // auditoría. La comprobación canónica posterior sigue siendo obligatoria.
        // No aplicar esto a OldValuesJson/NewValuesJson: no son texto de selección.
        audits = audits.Where(row =>
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("SEED") ||
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("IMPORT") ||
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("CARGA") ||
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("CONNECTOR") ||
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("MATRIZ") ||
            EF.Functions.Collate((row.Action ?? "") + " " + (row.Message ?? "") + " " + (row.Module ?? "") + " " + (row.Category ?? ""), "Latin1_General_100_BIN2").ToUpper().Contains("MATRIX"));
        var roots = new[] { batches.Select(row => row.Id), runs.Select(row => row.Id), audits.Select(row => row.Id) };
        for (var kind = 0; kind < roots.Length; kind++)
        {
            var sourceKind = kind;
            await foreach (var rows in CanonicalKeyWindowsAsync(roots[kind], ids =>
            {
                var window = new ReportLoadWindow(sourceKind == 0 ? ids : [], sourceKind == 1 ? ids : [], sourceKind == 2 ? ids : []);
                return BuildLoadEventRowsAsync(filters, from, to, int.MaxValue, ct, window);
            }, ct, maximumWindowSize: 1000, recompileWindowQuery: sourceKind == 2)) yield return rows;
        }
    }
}
