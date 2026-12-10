using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static string ApprovalTemporaryColumnType(string column) => column switch
    {
        // Límites demostrados por las conversiones del constructor canónico.
        // Nombres, códigos históricos, motivos y contexto conservan nvarchar(max).
        "__sort_id" => "nvarchar(128)",
        "solicitud" or "ciclo" or "solicitante_id" or "recurso_id" => "nvarchar(36)",
        "fecha_solicitud" or "fecha_resolucion" or "fecha_decision" or "fecha_verificacion" => "nvarchar(32)",
        "nivel" or "niveles_requeridos" or "niveles_resueltos" or "decisiones_requeridas" or "decisiones_aprobadas" => "nvarchar(32)",
        "resultado_solicitud" or "tipo_designado" => "nvarchar(64)",
        _ => "nvarchar(max)"
    };

    private async Task<SqlProjectionSelection> ApprovalProjectionAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        _ = ApprovalReportOptions(filters);
        if (filters.TryGetValue("sortBy", out var requestedSort) && !string.IsNullOrWhiteSpace(requestedSort))
            ReportRowOrdering.EnsureSortable("APPROVAL_HISTORY", requestedSort.Trim().ToLowerInvariant());
        // Conservar las reglas canónicas de ciclos, obligaciones y captura histórica.
        // Hasta 250 ciclos viven en .NET, bajo el mismo presupuesto de bytes.
        // El conjunto global y sus claves de recorrido residen en tempdb.
        var name = "#ApprovalReport_" + Guid.NewGuid().ToString("N");
        var table = ReportSqlName(name);
        var cyclesTable = ReportSqlName(name + "_Cycles");
        var columns = ApprovalColumnLabels.Keys.Prepend("__sort_id").ToArray();
        await using (var create = ProjectionCommand("CREATE TABLE " + table + "(" + string.Join(',', columns.Select(column =>
            ReportSqlName(column) + " " + ApprovalTemporaryColumnType(column) + " NULL")) + ");", new Dictionary<string, object?>()))
            await create.ExecuteNonQueryAsync(ct);

        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS " + table + "; DROP TABLE IF EXISTS " + cyclesTable + ";", new Dictionary<string, object?>());
                drop.CommandTimeout = 5;
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o el cierre de la conexión también retiran la temporal. */ }
        }

        try
        {
            var descriptors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Resolver los mínimos una sola vez. Repetir GROUP BY sobre todos los
            // flujos por cada ventana hacía crecer innecesariamente las lecturas.
            await using (var prepareCycles = ProjectionCommand("CREATE TABLE " + cyclesTable
                + "([FirstId] bigint NOT NULL PRIMARY KEY CLUSTERED,[CycleId] uniqueidentifier NOT NULL); INSERT " + cyclesTable
                + "([FirstId],[CycleId]) SELECT MIN(workflow.Id),workflow.ReportCycleId FROM " + ReportSqlTable<ApprovalWorkflow>("workflow")
                + " GROUP BY workflow.ReportCycleId;", new Dictionary<string, object?>()))
                await prepareCycles.ExecuteNonQueryAsync(ct);
            using var batch = new DataTable();
            foreach (var column in columns) batch.Columns.Add(column, typeof(string));
            using var bulk = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
                (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            {
                DestinationTableName = name, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120,
                EnableStreaming = true, BatchSize = 256
            };
            foreach (var column in columns) bulk.ColumnMappings.Add(column, column);
            long cursor = 0;
            while (true)
            {
                using var budget = ReportReadBudget.Begin();
                var cycles = new List<(Guid CycleId, long FirstId)>(250);
                await using (var keys = ProjectionCommand("SELECT TOP(250) [CycleId],[FirstId] FROM " + cyclesTable
                    + " WHERE [FirstId]>@cursor ORDER BY [FirstId];", new Dictionary<string, object?> { ["@cursor"] = cursor }))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(keys, ct))
                    while (await reader.ReadAsync(ct)) cycles.Add((reader.GetGuid(0), reader.GetInt64(1)));
                if (cycles.Count == 0) break;
                var rows = await BuildApprovalRowsAsync(filters, from, to, int.MaxValue, ct, cycles.Select(cycle => cycle.CycleId).ToArray());
                long characters = 0;
                foreach (var row in rows)
                {
                    foreach (var key in row.Keys.Where(key => columns.Contains(key, StringComparer.OrdinalIgnoreCase))) descriptors.Add(key);
                    batch.Rows.Add(columns.Select(column => (object?)row.GetValueOrDefault(column) ?? DBNull.Value).ToArray());
                    characters += row.Values.Sum(value => (long)value.Length);
                    if (batch.Rows.Count >= 256 || characters >= 1_048_576)
                    {
                        await bulk.WriteToServerAsync(batch, ct);
                        batch.Clear(); characters = 0;
                    }
                }
                if (batch.Rows.Count > 0) { await bulk.WriteToServerAsync(batch, ct); batch.Clear(); }
                cursor = cycles[^1].FirstId;
            }
            var aggregates = new Dictionary<string, string>
            {
                ["Solicitudes/ciclos"] = "COUNT_BIG(DISTINCT ciclo COLLATE Latin1_General_100_BIN2)"
            };
            foreach (var (label, state) in new[] { ("Pendientes", "Pendiente"), ("Bloqueadas", "Aprobación bloqueada"), ("Aprobadas", "Aprobada"), ("Rechazadas", "Rechazada") })
                aggregates[label] = $"COUNT_BIG(DISTINCT CASE WHEN resultado_solicitud COLLATE Latin1_General_100_BIN2={ReportSqlLiteral(state)} THEN ciclo COLLATE Latin1_General_100_BIN2 END)";
            aggregates["Filas de detalle"] = "COUNT_BIG(*)";
            aggregates["Solicitantes"] = "COUNT_BIG(DISTINCT CASE WHEN solicitante_id<>N'—' THEN solicitante_id COLLATE Latin1_General_100_BIN2 END)";
            var ordering = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sortBy"] = filters.GetValueOrDefault("sortBy", "fecha_solicitud"),
                ["sortDir"] = filters.GetValueOrDefault("sortBy") is not null ? filters.GetValueOrDefault("sortDir", "asc") : "desc"
            };
            return SelectProjection("APPROVAL_HISTORY", new("SELECT * FROM " + table, columns,
                "TRY_CONVERT(datetimeoffset,fecha_solicitud) DESC,[__sort_id] COLLATE Latin1_General_100_BIN2", aggregates,
                columns.Where(descriptors.Contains).ToArray()), ordering, new Dictionary<string, object?>()) with { Release = Release };
        }
        catch { await Release(); throw; }
    }
}
