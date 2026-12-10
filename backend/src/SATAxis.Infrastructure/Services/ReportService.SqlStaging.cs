using System.Data;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static string SqlPositiveReportValue(string expression) => ReportSqlContainsAny(expression,
        "Sí", "Si", "Correcto", "Aprobado", "Completado", "Completada", "Success", "Verified", "Executed", "Activo", "Active");
    private static string SqlNegativeReportValue(string expression) => ReportSqlContainsAny(expression,
        "No", "Error", "Failed", "Fallido", "Fallida", "Revocado", "Revoked", "Con error");

    private static IReadOnlyDictionary<string, string> DefaultStagedListAggregates(IReadOnlyCollection<string> columns)
    {
        string Distinct(string field, bool identity = false)
        {
            if (!columns.Contains(field, StringComparer.OrdinalIgnoreCase)) return "CAST(0 AS bigint)";
            var value = ReportSqlValue(ReportSqlName(field));
            var predicate = $"NOT ({value}=N'—' AND DATALENGTH({value})=2)";
            if (identity) predicate += " AND NOT " + ReportSqlContainsAny(value, "no identificada", "sin identificar");
            // El terminador conserva los espacios finales al contar con semántica ordinal.
            return $"COUNT_BIG(DISTINCT CASE WHEN {predicate} THEN UPPER({value}) COLLATE Latin1_General_100_BIN2+NCHAR(31) END)";
        }
        return new Dictionary<string, string>
        {
            ["Filas"] = "COUNT_BIG(*)", ["Identidades"] = Distinct("persona", true), ["Cuentas"] = Distinct("cuenta"),
            ["Privilegiadas"] = columns.Contains("privilegiada", StringComparer.OrdinalIgnoreCase)
                ? "COUNT_BIG(CASE WHEN " + SqlPositiveReportValue("privilegiada") + " THEN 1 END)" : "CAST(0 AS bigint)",
            ["Plataformas Técnicas"] = Distinct("plataforma_tecnica")
        };
    }

    private static string CanonicalListSqlOrder(string field, IReadOnlyDictionary<string, string> filters, string secondary = "nombre",
        string? primaryKey = null, string? missing = null)
    {
        var text = ReportSqlTrim(ReportSqlName(field));
        var next = ReportSqlTrim(ReportSqlName(secondary));
        var direction = filters.GetValueOrDefault("sortDir", "asc").Equals("desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var prefix = missing == "1=0" ? string.Empty : $"CASE WHEN {missing ?? $"NULLIF({text},N'') IS NULL"} THEN 1 ELSE 0 END,";
        var tie = field == secondary && primaryKey is null ? string.Empty
            : $",CASE WHEN NULLIF({next},N'') IS NULL THEN 1 ELSE 0 END,{next} COLLATE Modern_Spanish_100_CI_AI";
        return prefix + (primaryKey ?? text + " COLLATE Modern_Spanish_100_CI_AI") + " " + direction
            + tie + ",TRY_CONVERT(bigint,__sort_id)";
    }
    // Las reglas que necesitan presentación canónica en .NET se leen por ventanas.
    // La ordenación, el conteo y la página global usan tempdb, nunca una lista de N filas.
    private async Task<SqlProjectionSelection> StageCanonicalProjectionAsync(string code, IReadOnlyList<string> columns,
        IAsyncEnumerable<List<Dictionary<string, string>>> windows, IReadOnlyDictionary<string, string> aggregates,
        string defaultOrder, IReadOnlyDictionary<string, string> filters, CancellationToken ct, int maximumBatchRows = 100,
        IReadOnlyList<string>? storedColumns = null)
    {
        storedColumns ??= columns;
        var batchLimit = Math.Clamp(maximumBatchRows, 1, 4096);
        var name = "#CanonicalReport_" + Guid.NewGuid().ToString("N");
        var table = ReportSqlName(name);
        var overview = code.Equals("LIST_AGILE_OVERVIEW", StringComparison.OrdinalIgnoreCase);
        string ColumnType(string column) => code.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase)
            ? CertificationTemporaryColumnType(column)
            : code.Equals("ACCESS_BY_PERSON", StringComparison.OrdinalIgnoreCase) ? column switch
        {
            "__sort_id" => "nvarchar(128)", "__person_id" or "__account_id" => "nvarchar(36)",
            "__default_phase" => "nvarchar(1)", _ => "nvarchar(max)"
        } : overview ? column switch
        {
            "__sort_id" or "__parent_key" => "nvarchar(128)", "__kind" => "nvarchar(16)",
            "__source_ordinal" or "__root_bucket" => "nvarchar(32)", _ => "nvarchar(max)"
        } : "nvarchar(max)";
        var indexes = overview ? ",[__name_hash] binary(32) NULL,"
            + "INDEX IX_OverviewKey UNIQUE NONCLUSTERED([__sort_id]),INDEX IX_OverviewName NONCLUSTERED([__name_hash])" : "";
        await using (var create = ProjectionCommand("CREATE TABLE " + table + "(" + string.Join(',', storedColumns.Select(column =>
            ReportSqlName(column) + " " + ColumnType(column) + " NULL")) + indexes + ");", new Dictionary<string, object?>()))
            await create.ExecuteNonQueryAsync(ct);
        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS " + table + ";", new Dictionary<string, object?>());
                drop.CommandTimeout = 5;
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o el cierre de conexión también retiran la temporal. */ }
        }
        try
        {
            var descriptors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var remainingDescriptors = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
            using var batch = new DataTable();
            foreach (var column in storedColumns) batch.Columns.Add(column, typeof(string));
            using var bulk = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
                (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            {
                DestinationTableName = name, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120, EnableStreaming = true, BatchSize = batchLimit
            };
            foreach (var column in storedColumns) bulk.ColumnMappings.Add(column, column);
            await foreach (var rows in windows.WithCancellation(ct))
            {
                long windowCharacters = 0, batchCharacters = 0;
                foreach (var row in rows)
                {
                    var size = row.Values.Sum(value => (long)value.Length);
                    windowCharacters += size;
                    if (size > 4_194_304 || windowCharacters > 8_388_608)
                        throw new InvalidOperationException("Los datos del reporte superan la capacidad de una ventana de lectura. Reduzca el alcance de la consulta.");
                    if (remainingDescriptors.Count > 0)
                        foreach (var key in row.Keys)
                            if (remainingDescriptors.Remove(key)) descriptors.Add(key);
                    batch.Rows.Add(storedColumns.Select(column => (object?)row.GetValueOrDefault(column) ?? DBNull.Value).ToArray());
                    batchCharacters += storedColumns.Sum(column => (long)(row.GetValueOrDefault(column)?.Length ?? 0));
                    if (batch.Rows.Count >= batchLimit || batchCharacters >= 1_048_576)
                    {
                        await bulk.WriteToServerAsync(batch, ct); batch.Clear(); batchCharacters = 0;
                    }
                }
                if (batch.Rows.Count > 0) { await bulk.WriteToServerAsync(batch, ct); batch.Clear(); }
            }
            var ordering = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
                || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            if (filters.TryGetValue("sortBy", out var sortBy)) ordering["sortBy"] = sortBy;
            if (filters.TryGetValue("sortDir", out var sortDir)) ordering["sortDir"] = sortDir;
            return SelectProjection(code, new("SELECT * FROM " + table, storedColumns, defaultOrder, aggregates,
                columns.Where(descriptors.Contains).ToArray()), ordering, new Dictionary<string, object?>()) with { Release = Release, TemporaryTable = table };
        }
        catch { await Release(); throw; }
    }

    private static readonly string[] AuditProjectionColumns = ("__sort_id fecha usuario solicitado_por autor_motivo tarea_origen categoria modulo accion entidad registro "
        + "campos_modificados antes despues cambio motivo resultado severidad ip ruta metodo codigo error_code mensaje detalle_error justificacion fuente tipo_evento detalle_tecnico correlacion_tecnica").Split(' ');

    private async Task<SqlProjectionSelection> AuditProjectionAsync(string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting)
    {
        var native = await TryAuditNativeProjectionAsync(code,filters,from,to,ct,exporting);
        if (native is not null) return native;
        if (filters.TryGetValue("sortBy", out var sortBy) && !string.IsNullOrWhiteSpace(sortBy)) ReportRowOrdering.EnsureSortable(code, sortBy);
        var aggregates = new Dictionary<string, string>
        {
            ["Eventos"] = "COUNT_BIG(*)",
            ["Correctos"] = "COUNT_BIG(CASE WHEN " + SqlPositiveReportValue("resultado") + " THEN 1 END)",
            ["Errores"] = "COUNT_BIG(CASE WHEN " + SqlNegativeReportValue("resultado") + " THEN 1 END)",
            ["Usuarios"] = "COUNT_BIG(DISTINCT CASE WHEN usuario<>N'—' THEN UPPER(usuario) COLLATE Latin1_General_100_BIN2 END)",
            ["Módulos"] = "COUNT_BIG(DISTINCT CASE WHEN modulo<>N'—' THEN UPPER(modulo) COLLATE Latin1_General_100_BIN2 END)"
        };
        return await StageCanonicalProjectionAsync(code, AuditProjectionColumns, AuditWindowsAsync(code, filters, from, to, ct), aggregates,
            "TRY_CONVERT(datetimeoffset,fecha) DESC,[__sort_id] COLLATE Latin1_General_100_BIN2", filters, ct);
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> AuditWindowsAsync(string code,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken ct)
    {
        var source = _db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted);
        if (from.HasValue) source = source.Where(row => row.Timestamp >= from.Value);
        if (to.HasValue) source = source.Where(row => row.Timestamp <= to.Value);
        if (code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)) source = AuditLogApplicationService.ApplyBusinessVisibility(source, includeTechnical: false);
        await foreach (var rows in CanonicalRootWindowsAsync(source,
            ids => BuildAuditRowsAsync(code, filters, from, to, int.MaxValue, ct, ids, includeDetails: false), ct))
            yield return rows;
    }
}
