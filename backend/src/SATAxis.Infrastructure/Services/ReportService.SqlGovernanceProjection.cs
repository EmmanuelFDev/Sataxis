using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    internal async Task<(long[] Ids, int Total, int Page)> ReadGovernanceKeyPageAsync(string entityType,
        IQueryable keySource, int page, int size, string? direction, CancellationToken ct)
    {
        using var source = keySource.CreateDbCommand();
        var parameters = source.Parameters.Cast<System.Data.Common.DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => (object?)parameter.Value);
        const string columns = "__sort_id __public_id nombre tareas_pendientes __sort_governance";
        var query = "SELECT CONVERT(nvarchar(32),e.Id) __sort_id,LOWER(CONVERT(nvarchar(36),e.PublicId)) __public_id,e.Name nombre,N'' tareas_pendientes,N'' __sort_governance FROM ("
            + source.CommandText + ") e";
        var order = "CASE WHEN DATALENGTH(__sort_governance)=0 THEN 1 ELSE 0 END,__sort_governance COLLATE Modern_Spanish_100_CI_AS "
            + (direction?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC")
            + ",nombre COLLATE Modern_Spanish_100_CI_AS,TRY_CONVERT(bigint,__sort_id)";
        var raw = SelectProjection("CATALOG_KEYS", new(query, columns.Split(' '), order, new Dictionary<string, string>()),
            new Dictionary<string, string>(), parameters);
        await using var selection = await WithGovernanceProjectionAsync("CATALOG_KEYS", entityType, raw,
            new Dictionary<string, string> { ["sortBy"] = "governance" }, new Dictionary<string, string>(), false, ct);
        var summary = await ReadProjectionSummaryAsync(selection, ct);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(summary.Total / (double)size)));
        var ids = new List<long>(size);
        await foreach (var row in ReadProjectionRowsAsync(selection, ["__sort_id"], ct, (long)(page - 1) * size, size))
            ids.Add(long.Parse(row["__sort_id"], CultureInfo.InvariantCulture));
        return (ids.ToArray(), summary.Total, page);
    }

    private static bool IsGovernanceColumnFilter(string key) => key.Equals("column_tareas_pendientes", StringComparison.OrdinalIgnoreCase)
        || key.Equals("field_tareas_pendientes", StringComparison.OrdinalIgnoreCase)
        || key.Equals("tareas_pendientes", StringComparison.OrdinalIgnoreCase);

    private async Task EnrichProjectionGovernanceAsync(string entityType, List<Dictionary<string, string>> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var ids = rows.ToDictionary(row => long.Parse(row["__sort_id"], CultureInfo.InvariantCulture), row => Guid.Parse(row["__public_id"]));
        var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, entityType, ids, ct);
        var pending = entityType == "BusinessApplication" ? own
            : await EntityPendingOperationSummaryQuery.VisibleAsync(_db, entityType, ids, own, ct);
        foreach (var row in rows)
        {
            var id = long.Parse(row["__sort_id"], CultureInfo.InvariantCulture);
            var operations = pending.GetValueOrDefault(id) ?? [];
            if (entityType is "AgileTribe" or "AgileSquad" or "AgileChapter" or "AgileGuild" or "AgileRole" or "AgileStructureRoleConfiguration")
                operations = operations.Where(operation => operation.AdministrativeClosure is null).ToArray();
            row["tareas_pendientes"] = string.Join('\u001F', operations.Select(GovernedOperationPresentation.Label)
                .Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.OrdinalIgnoreCase));
            row["__sort_governance"] = GovernedOperationPresentation.Label(operations.FirstOrDefault());
        }
    }

    private async Task<SqlProjectionSelection> WithGovernanceProjectionAsync(string code, string entityType,
        SqlProjectionSelection selection, IReadOnlyDictionary<string, string> filters,
        IReadOnlyDictionary<string, string> columnFilters, bool exporting, CancellationToken ct)
    {
        var global = columnFilters.Any(pair => IsGovernanceColumnFilter(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            || OptionalReportFilter(filters, "sortBy")?.ToLowerInvariant() is "governance" or "tareas_pendientes";
        var exportGovernance = !global && exporting && ResolveReportColumns(code, ProjectionColumnDescriptors(selection), ReadSelectedColumns(filters))
            .Contains("tareas_pendientes", StringComparer.OrdinalIgnoreCase);
        if (!global && !exportGovernance)
            return selection with { PageEnricher = (rows, token) => EnrichProjectionGovernanceAsync(entityType, rows, token) };

        var name = "#ReportGovernance_" + Guid.NewGuid().ToString("N");
        var table = ReportSqlName(name);
        // CREATE sin parámetros: sp_executesql limitaría la vida de la temporal
        // al RPC y SqlBulkCopy no podría encontrarla en la sesión exterior.
        await using (var create = ProjectionCommand($"CREATE TABLE {table} (Id bigint NOT NULL PRIMARY KEY, Label nvarchar(max) NOT NULL, SortLabel nvarchar(max) NOT NULL);", new Dictionary<string, object?>()))
            await create.ExecuteNonQueryAsync(ct);
        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS " + table, new Dictionary<string, object?>());
                drop.CommandTimeout = 5;
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o cierre de conexión retira la temporal; conservar el error original. */ }
            finally { await selection.DisposeAsync(); }
        }
        try
        {
            using var batch = new DataTable();
            batch.Columns.Add("Id", typeof(long)); batch.Columns.Add("Label", typeof(string)); batch.Columns.Add("SortLabel", typeof(string));
            using var bulk = new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(), SqlBulkCopyOptions.Default,
                (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction())
            { DestinationTableName = name, EnableStreaming = true, BatchSize = 1000, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120 };
            foreach (DataColumn column in batch.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            long cursor = 0;
            var size = 1000;
            while (true)
            {
                using var budget = ReportReadBudget.Begin();
                var rows = new List<Dictionary<string, string>>(size);
                try
                {
                    var parameters = selection.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value);
                    parameters["@governanceCursor"] = cursor; parameters["@governanceSize"] = size;
                    await using (var command = ProjectionCommand(ProjectionCte(selection)
                        + "SELECT TOP(@governanceSize) __sort_id,__public_id FROM ReportRows WHERE TRY_CONVERT(bigint,__sort_id)>@governanceCursor ORDER BY TRY_CONVERT(bigint,__sort_id);", parameters))
                    await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                    {
                        while (await reader.ReadAsync(ct)) rows.Add(new(StringComparer.OrdinalIgnoreCase)
                        { ["__sort_id"] = reader.GetString(0), ["__public_id"] = reader.GetString(1) });
                    }
                    if (rows.Count == 0) break;
                    await EnrichProjectionGovernanceAsync(entityType, rows, ct);
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                { size = Math.Max(1, size / 2); continue; }
                long characters = 0;
                foreach (var row in rows)
                {
                    characters += row["tareas_pendientes"].Length + (long)row["__sort_governance"].Length;
                    if (characters > 4_194_304)
                        throw new InvalidOperationException("Las etiquetas de gobierno superan la capacidad de una ventana del reporte.");
                    if (row["tareas_pendientes"].Length > 0 || row["__sort_governance"].Length > 0)
                        batch.Rows.Add(long.Parse(row["__sort_id"], CultureInfo.InvariantCulture), row["tareas_pendientes"], row["__sort_governance"]);
                }
                if (batch.Rows.Count > 0) { await bulk.WriteToServerAsync(batch, ct); batch.Clear(); }
                cursor = long.Parse(rows[^1]["__sort_id"], CultureInfo.InvariantCulture);
                if (budget.HasSpareCapacity) size = Math.Min(1000, size * 2);
            }
            var query = "SELECT " + string.Join(',', selection.Source.Columns.Select(column => column switch
            {
                "tareas_pendientes" => "COALESCE(g.Label,N'') AS [tareas_pendientes]",
                "__sort_governance" => "COALESCE(g.SortLabel,N'') AS [__sort_governance]",
                _ => "r." + ReportSqlName(column)
            })) + " FROM (" + selection.Source.Query + ") r LEFT JOIN " + table + " g ON g.Id=TRY_CONVERT(bigint,r.__sort_id)";
            return SelectProjection(code, selection.Source with { Query = query }, columnFilters, selection.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value))
                with { SeparateAggregates = selection.SeparateAggregates, Release = Release };
        }
        catch { await Release(); throw; }
    }
}
