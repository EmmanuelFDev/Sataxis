using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class FormalCatalogNotice
{
    internal static async Task<bool> PublishControlAsync(SataxisDbContext db, ExecutionQueueItem root, ExecutionQueueItem controlled,
        Guid commandId, bool resume, CancellationToken ct)
    {
        if (root.EntityId is not > 0) return false;
        var context = await ReadAsync(db, root.Id, ct);
        if (context is null) return false;
        var operationId = context.OperationId ?? root.PublicId;
        var completedKey = CatalogModelNotice.Key(operationId);
        if (db.NotificationOccurrences.Local.Any(notice => notice.EventKey == completedKey)
            || await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey == completedKey, ct)) return true;
        var recipients = context.ControlRecipients ?? (root.RequestedBySysUserId.HasValue
            ? new Dictionary<long, string> { [root.RequestedBySysUserId.Value] = "Solicitante del cambio" } : []);
        await CatalogControlNotice.PublishFactAsync(db, root, controlled, commandId, resume,
            context.ResourceType, context.ResourceId, context.Name, recipients, ct, operationId: operationId);
        return true;
    }

}
