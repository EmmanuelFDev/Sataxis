using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class NotificationEmailPreparation
{
    internal static async Task ReconcileTransportAsync(SataxisDbContext db, CancellationToken ct)
    {
        var finished = db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => x.State == EntityState.Modified
            && x.Entity.JobType == ExecutionQueueTypes.Notification && x.Property(row => row.Status).IsModified
            && x.Entity.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled).Select(x => x.Entity).ToArray();
        foreach (var item in finished)
        {
            var delivery = db.Notifications.Local.FirstOrDefault(x => x.ExecutionQueueItemId == item.Id)
                ?? await db.Notifications.SingleOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id, ct);
            if (delivery is null || delivery.Status is "Sent" or "Suppressed") continue;
            delivery.MayHaveBeenDelivered |= delivery.Status == "Sending";
            delivery.Status = item.Status == ExecutionQueueStatuses.Failed ? "Failed" : "Suppressed";
            delivery.LastAttemptOutcome = delivery.MayHaveBeenDelivered ? "Uncertain" : delivery.Status;
            if (string.IsNullOrEmpty(delivery.LastDeliveryErrorCode))
                delivery.LastDeliveryErrorCode = item.Status == ExecutionQueueStatuses.Failed ? "EMAIL_TRANSPORT_FAILED" : "EMAIL_TRANSPORT_CANCELLED";
            await PrepareCorrectiveAsync(db, delivery, ReadContext(delivery), ct);
        }
    }
}
