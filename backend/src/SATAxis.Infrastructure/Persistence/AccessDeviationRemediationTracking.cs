using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Actualiza el desvío cuando una remediación se retira o vuelve a abrirse.</summary>
internal static class AccessDeviationRemediationTracking
{
    internal static IEnumerable<AccessRemediationTask> ChangedTasks(SataxisDbContext db)
        => db.ChangeTracker.Entries<AccessRemediationTask>().Where(entry => entry.State == EntityState.Modified
            && !entry.Entity.IsDeleted && (entry.Entity.AccessDeviationId.HasValue || entry.Entity.CertificationItemId.HasValue)
            && entry.Property(task => task.Status) is { IsModified: true } status
            && status.CurrentValue != status.OriginalValue
            && (IsWithdrawn(status.CurrentValue) || IsWithdrawn(status.OriginalValue)
                && status.CurrentValue is AccessRemediationStatuses.Created or AccessRemediationStatuses.Approved))
            .Select(entry => entry.Entity);

    internal static async Task ApplyAsync(SataxisDbContext db, AccessRemediationTask[] tasks, CancellationToken ct)
    {
        var deviationIds = tasks.Select(task => task.AccessDeviationId).OfType<long>().Distinct().ToArray();
        var itemIds = tasks.Where(task => !task.AccessDeviationId.HasValue)
            .Select(task => task.CertificationItemId).OfType<long>().Distinct().ToArray();
        var detections = await db.AccessDeviations.AsNoTracking()
            .Where(deviation => deviationIds.Contains(deviation.Id)
                || deviation.CertificationItemId.HasValue && itemIds.Contains(deviation.CertificationItemId.Value))
            .Include(deviation => deviation.TrackingCase).ToListAsync(ct);

        foreach (var group in detections.GroupBy(deviation => deviation.AccessDeviationCaseId ?? -deviation.Id))
        {
            var detection = group.First();
            var tracking = detection.TrackingCase is { } freshCase ? Track(db, freshCase).Entity : null;
            if (tracking is not null && db.Entry(tracking).Property(value => value.Status).IsModified)
                continue;
            var status = tracking?.Status ?? detection.Status;
            var reopened = tasks.Any(task => !IsWithdrawn(task.Status) && group.Any(origin => task.AccessDeviationId is long id
                ? id == origin.Id : task.CertificationItemId == origin.CertificationItemId));

            string newStatus;
            if (reopened && status is (AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview))
                newStatus = AccessDeviationStatuses.PendingRemediation;
            else if (!reopened && status == AccessDeviationStatuses.PendingRemediation
                && !(await AccessDeviationRemediationQuery.ReadAsync(db, detection, detection.CertificationItemId, ct,
                    includePendingChanges: true)).BlocksDecision)
                newStatus = PreviousReviewStatus(tracking);
            else
                continue;

            if (tracking is null)
            {
                var entry = Track(db, detection);
                if (!entry.Property(value => value.Status).IsModified) entry.Entity.Status = newStatus;
                continue;
            }

            tracking.Status = newStatus;
            AccessDeviationTrackingPersistence.RecordStateChange(db, tracking, detection.PublicId, null);
            var siblings = await db.AccessDeviations.AsNoTracking()
                .Where(origin => origin.AccessDeviationCaseId == tracking.Id).ToListAsync(ct);
            foreach (var sibling in siblings)
                Track(db, sibling).Entity.Status = newStatus;
            foreach (var origin in db.AccessDeviations.Local.Where(origin => origin.TrackingCase == tracking
                && db.Entry(origin).State == EntityState.Added))
                origin.Status = newStatus;
        }
    }

    private static EntityEntry<TEntity> Track<TEntity>(SataxisDbContext db, TEntity fresh) where TEntity : PublicEntity
    {
        var tracked = db.Set<TEntity>().Local.FirstOrDefault(entity => entity.Id == fresh.Id);
        if (tracked is null)
        {
            // La consulta puede traer navegaciones con copias de detecciones ya cargadas.
            // Registrar sólo esta fila; Attach intentaría incorporar todo el grafo.
            var freshEntry = db.Entry(fresh);
            freshEntry.State = EntityState.Unchanged;
            return freshEntry;
        }
        var entry = db.Entry(tracked);
        if (entry.State == EntityState.Unchanged)
        {
            entry.CurrentValues.SetValues(fresh);
            entry.OriginalValues.SetValues(fresh);
            entry.State = EntityState.Unchanged;
        }
        return entry;
    }

    private static bool IsWithdrawn(string status)
        => status is AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Cancelled;

    private static string PreviousReviewStatus(AccessDeviationCase? tracking)
    {
        var history = tracking is null ? null : JsonSerializer.Deserialize<AccessDeviationStateChange[]>(tracking.StateHistoryJson);
        var previous = history?.LastOrDefault(change => change.Status == AccessDeviationStatuses.PendingRemediation
            && change.PreviousStatus != change.Status)?.PreviousStatus;
        return previous == AccessDeviationStatuses.InReview ? AccessDeviationStatuses.InReview : AccessDeviationStatuses.Open;
    }
}
