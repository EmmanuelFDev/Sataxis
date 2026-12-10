using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public static class RecipientRetentionReviewQuery
{
    public static async Task<RecipientRetentionReviewResultsPage?> ReadAsync(SataxisDbContext db, Guid id,
        int page, int pageSize, CancellationToken ct)
    {
        var work = await db.ExecutionQueueItems.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id
            && x.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview && x.RequestSource == "SATAxis.RevisionVinculos", ct);
        var checkpoint = work is null ? null : RecipientRetentionReviewCheckpoint.Read(work.ResultJson);
        if (work is null || checkpoint is null || checkpoint.RequestId != id) return null;
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        // Último resultado por selección en SQL. No cargar ni serializar toda la población.
        var entity = db.Model.FindEntityType(typeof(ExecutionQueueItemLog))!;
        static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";
        var table = Quote(entity.GetSchema() ?? SataxisDbContext.DefaultSchema) + "." + Quote(entity.GetTableName()!);
        var rows = db.ExecutionQueueItemLogs.FromSqlRaw($"SELECT l.* FROM {table} AS l WHERE l.ExecutionQueueItemId = @rootId AND l.IsDeleted = 0 "
            + "AND JSON_VALUE(l.DetailsJson, '$.entryId') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM " + table
            + " AS newer WHERE newer.ExecutionQueueItemId = l.ExecutionQueueItemId AND newer.IsDeleted = 0 AND newer.Id > l.Id "
            + "AND JSON_VALUE(newer.DetailsJson, '$.entryId') = JSON_VALUE(l.DetailsJson, '$.entryId'))",
            new SqlParameter("@rootId", work.Id)).AsNoTracking();
        var total = await rows.CountAsync(ct);
        var json = await rows.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => x.DetailsJson).ToArrayAsync(ct);
        var entries = json.Select(x => JsonSerializer.Deserialize<RecipientRetentionReviewEntry>(x, new JsonSerializerOptions(JsonSerializerDefaults.Web))!).ToArray();
        var business = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, work, [], ct);
        var pendingChildren = await db.ExecutionQueueItems.AsNoTracking().CountAsync(x => x.ParentExecutionQueueItemId == work.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution && x.Status != ExecutionQueueStatuses.Completed
            && x.Status != ExecutionQueueStatuses.Cancelled && x.Status != ExecutionQueueStatuses.Failed, ct);
        return new(entries, total, page, pageSize, checkpoint.Reviewed, checkpoint.Retired, checkpoint.Retained,
            Math.Max(checkpoint.PendingVerification, pendingChildren), checkpoint.Failed, checkpoint.Omitted,
            work.Status == ExecutionQueueStatuses.Completed && checkpoint.PendingVerification == 0 && !business.Pending);
    }
}
