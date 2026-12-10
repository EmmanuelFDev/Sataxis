using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    private async Task<AccessChangeOperationalTotals> ReadTaskTotalsAsync(IQueryable<ExecutionQueueItem> query, int total, CancellationToken ct)
    {
        if (_db.Database.IsSqlServer())
        {
            await using var command = query.Select(x => new { x.Id, x.Status, x.PayloadJson, x.ResultJson }).CreateDbCommand();
            var source = command.CommandText;
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = _db.Database.GetCommandTimeout() ?? 120;
            // OPENJSON conserva el tipo numérico: "3" no se acepta como affectedPersons=3.
            command.CommandText = """
                SELECT COALESCE(SUM(CONVERT(bigint,affected.Number)),0),
                    COALESCE(SUM(CASE WHEN q.Status=N'Paused' AND (s.Status=N'PendingApproval' OR (s.Status IS NULL AND approved.Value=0)) THEN 1 ELSE 0 END),0),
                    COALESCE(SUM(CASE WHEN q.Status IN(N'Scheduled',N'Queued') OR (q.Status=N'Paused' AND (s.Status=N'PendingExecution' OR (s.Status IS NULL AND approved.Value=1))) THEN 1 ELSE 0 END),0),
                    COALESCE(SUM(CASE WHEN q.Status IN(N'Running',N'Failed',N'Retry') THEN 1 ELSE 0 END),0)
                FROM (
                """ + source + """
                ) q
                LEFT JOIN sataxis.AccessChangeEntitySnapshot s ON s.ExecutionQueueItemId=q.Id AND s.IsDeleted=0
                CROSS APPLY (SELECT CASE WHEN CHARINDEX(N'"approved":true',q.ResultJson COLLATE Latin1_General_100_CI_AS)>0 THEN 1 ELSE 0 END AS Value) approved
                OUTER APPLY (SELECT TOP(1) TRY_CONVERT(int,j.value) AS Number
                    FROM OPENJSON(CASE WHEN ISJSON(q.PayloadJson)=1 THEN q.PayloadJson ELSE N'{}' END) j
                    WHERE j.[key] COLLATE Latin1_General_100_BIN2 IN(N'affectedPersons',N'AffectedPersons')
                        AND j.type=2 AND TRY_CONVERT(int,j.value) IS NOT NULL
                    ORDER BY CASE WHEN j.[key] COLLATE Latin1_General_100_BIN2=N'affectedPersons' THEN 0 ELSE 1 END) affected
                """;
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            return new(total, Convert.ToInt32(reader.GetValue(0)), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
        }
        var impacts = 0; var approval = 0; var ready = 0; var running = 0;
        await foreach (var row in query.Select(x => new { x.Status, x.PayloadJson, x.ResultJson,
            SnapshotStatus = _db.AccessChangeEntitySnapshots.Where(s => !s.IsDeleted && s.ExecutionQueueItemId == x.Id).Select(s => s.Status).FirstOrDefault()
        }).AsAsyncEnumerable().WithCancellation(ct))
        {
            impacts += ParseAffectedPersons(row.PayloadJson);
            var approved = row.ResultJson.Contains("\"approved\":true", StringComparison.OrdinalIgnoreCase);
            if (row.Status == "Paused" && (row.SnapshotStatus == "PendingApproval" || (row.SnapshotStatus is null && !approved))) approval++;
            else if (row.Status is "Scheduled" or "Queued" || row.Status == "Paused" && (row.SnapshotStatus == "PendingExecution" || row.SnapshotStatus is null && approved)) ready++;
            else if (row.Status is "Running" or "Failed" or "Retry") running++;
        }
        return new(total, impacts, approval, ready, running);
    }

    private async Task<List<Guid>> ReadTaskLabelPageAsync(IQueryable<ExecutionQueueItem> query, IQueryable<ModelChangeRequest> requests,
        string field, bool descending, int page, int size, CancellationToken ct)
    {
        // Las etiquetas compuestas siguen usando su única regla canónica. Sólo sus claves
        // y dos textos pasan a tempdb; nunca se mantienen los DTO de todo el resultado.
        var name = "#AccessChangeLabels_" + Guid.NewGuid().ToString("N");
        var connection = (SqlConnection)_db.Database.GetDbConnection();
        var transaction = (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
        SqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = _db.Database.GetCommandTimeout() ?? 120 };
        await using (var create = Command($"CREATE TABLE [{name}](PublicId uniqueidentifier NOT NULL PRIMARY KEY,Id bigint NOT NULL,Label nvarchar(max) NOT NULL,EntityLabel nvarchar(max) NOT NULL)"))
            await create.ExecuteNonQueryAsync(ct);
        try
        {
            using var data = new DataTable(); data.Columns.Add("PublicId", typeof(Guid)); data.Columns.Add("Id", typeof(long)); data.Columns.Add("Label", typeof(string)); data.Columns.Add("EntityLabel", typeof(string));
            using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction) { DestinationTableName = name, BatchSize = 100, BulkCopyTimeout = _db.Database.GetCommandTimeout() ?? 120 };
            foreach (DataColumn column in data.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            foreach (var direct in new[] { false, true })
            {
                long cursor = 0; var window = 100;
                while (true)
                {
                    List<AccessChangeTaskDto> rows;
                    using var budget = ReportReadBudget.Begin();
                    try
                    {
                        if (direct)
                            rows = await ReadLocalPageAsync(requests.Where(x => x.Id > cursor).OrderBy(x => x.Id).Take(window), ct);
                        else
                        {
                            var jobs = await query.AsNoTracking().Where(x => x.Id > cursor).OrderBy(x => x.Id).Take(window)
                                .Select(x => new ExecutionQueueItem { Id = x.Id, PublicId = x.PublicId, JobType = x.JobType, OperationType = x.OperationType,
                                    EntityType = x.EntityType, Status = x.Status, PayloadJson = x.PayloadJson, ResultJson = x.ResultJson }).ToListAsync(ct);
                            rows = jobs.Select(x => ToDto(x)).ToList();
                        }
                    }
                    catch (InvalidOperationException) when (budget.WindowExceeded && window > 1) { window = Math.Max(1, window / 2); continue; }
                    if (rows.Count == 0) break;
                    long batchCharacters = 0;
                    foreach (var dto in rows)
                    {
                        var label = field.Equals("status", StringComparison.OrdinalIgnoreCase) ? AccessChangeTaskDisplayOrdering.StatusLabel(dto) : dto.OperationLabel;
                        var entity = field.Equals("status", StringComparison.OrdinalIgnoreCase) ? "" : AccessChangeTaskDisplayOrdering.EntitySortLabel(dto);
                        if ((long)label.Length + entity.Length > 2_097_152) throw ReportReadBudget.Capacity();
                        if (data.Rows.Count > 0 && batchCharacters + label.Length + entity.Length > 524_288)
                        { await bulk.WriteToServerAsync(data, ct); data.Clear(); batchCharacters = 0; }
                        data.Rows.Add(dto.Id, dto.InternalId, label, entity);
                        batchCharacters += label.Length + entity.Length;
                    }
                    if (data.Rows.Count > 0) { await bulk.WriteToServerAsync(data, ct); data.Clear(); }
                    cursor = rows[^1].InternalId;
                }
            }
            var direction = descending ? "DESC" : "ASC";
            await using var select = Command($"SELECT PublicId FROM [{name}] ORDER BY CASE WHEN DATALENGTH(Label)=0 THEN 1 ELSE 0 END,Label COLLATE Modern_Spanish_100_CI_AS {direction},CASE WHEN DATALENGTH(EntityLabel)=0 THEN 1 ELSE 0 END,EntityLabel COLLATE Modern_Spanish_100_CI_AS {direction},Id,PublicId OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY");
            select.Parameters.AddWithValue("@offset", (long)(page - 1) * size); select.Parameters.AddWithValue("@size", size);
            var ids = new List<Guid>(size);
            await using (var reader = await select.ExecuteReaderAsync(ct)) while (await reader.ReadAsync(ct)) ids.Add(reader.GetGuid(0));
            return ids;
        }
        finally
        {
            try { await using var drop = Command($"DROP TABLE IF EXISTS [{name}]"); drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None); }
            catch { /* La transacción o el cierre de conexión retiran la temporal. */ }
        }
    }
}
