using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>El solicitante se congela en el flujo; la autoría del Worker se conserva en la tarea.</summary>
internal static partial class AccessRemediationRequesterResolver
{
    internal static async Task<long?> ForTaskAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        var original = await db.ApprovalWorkflows.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.SourceType == "Access" && x.SourceId == task.PublicId)
            .OrderBy(x => x.Id).Select(x => new { x.RequesterSysUserId }).FirstOrDefaultAsync(ct);
        if (original is not null) return original.RequesterSysUserId;
        var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
        if (context is { DeferredApprovalLevels: { Count: > 0 }, DeferredApprovalResolution: not null })
            return context.InitiatorUserId is Guid frozenUserId ? await db.SysUsers.AsNoTracking().IgnoreQueryFilters()
                .Where(user => user.PublicId == frozenUserId).Select(user => (long?)user.Id).SingleOrDefaultAsync(ct) : null;
        long? originId = null;
        if (task.Id > 0)
            originId = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.AccessRemediationTaskId == task.Id).OrderBy(x => x.Id)
                .Select(x => (long?)x.ExecutionQueueItemId).FirstOrDefaultAsync(ct);
        originId ??= task.ApprovalOriginExecutionQueueItemId;
        if (originId.HasValue) return await ForOriginAsync(db, originId.Value, ct);
        if (context is { InitiatorKind: "Human", InitiatorUserId: Guid userId })
            return await db.SysUsers.AsNoTracking().IgnoreQueryFilters()
                .Where(user => user.PublicId == userId).Select(user => (long?)user.Id).SingleOrDefaultAsync(ct)
                ?? task.CreatedBySysUserId;
        return task.CreatedBySysUserId;
    }

    internal static async Task<long?> ForOriginAsync(SataxisDbContext db, long originId, CancellationToken ct)
    {
        var visited = new HashSet<long>();
        while (visited.Count < 64)
        {
            if (!visited.Add(originId)) throw new InvalidOperationException("La solicitud conserva un ciclo de trabajos de origen.");
            var origin = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == originId, ct)
                ?? throw new InvalidOperationException("No se encontró el trabajo que conserva el solicitante original.");
            if (origin.RequestSource == "SATAxis.AgileExpiration")
            {
                using var payload = JsonDocument.Parse(origin.PayloadJson);
                if (payload.RootElement.TryGetProperty("authorizingTaskPublicId", out var value) && value.ValueKind != JsonValueKind.Null)
                {
                    if (!value.TryGetGuid(out var publicId))
                        throw new InvalidOperationException("El vencimiento no conserva una autorización de origen válida.");
                    originId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                        .Where(x => x.PublicId == publicId).Select(x => x.Id).SingleAsync(ct);
                    continue;
                }
            }
            if (origin.RequestedBySysUserId.HasValue) return origin.RequestedBySysUserId;
            if (origin.ParentExecutionQueueItemId.HasValue)
            {
                originId = origin.ParentExecutionQueueItemId.Value;
                continue;
            }
            return origin.CreatedBySysUserId ?? await ScheduledRequesterAsync(db, origin, ct);
        }
        throw new InvalidOperationException("La cadena de trabajos de origen supera el límite permitido.");
    }
}
