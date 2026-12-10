using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationalNoticeService
{
    internal static async Task<ExecutionQueueItem[]> ReadAccountPreparationOriginsAsync(SataxisDbContext db,
        IEnumerable<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var references = tasks.Select(ApplicationConnectorAccountRecipientAccessService.ReadPreparationCauses).ToArray();
        var causes = references.SelectMany(reference => reference.CauseIds).Distinct().ToArray();
        var preparations = references.Select(reference => reference.PreparationId).OfType<long>().Distinct().ToArray();
        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        var registrations = causes.Length == 0 ? [] : await queue.Where(item => !item.IsDeleted && causes.Contains(item.PublicId)
            && item.JobType == ExecutionQueueTypes.LogicalAccountRequirement).ToArrayAsync(ct);
        var originIds = registrations.Where(item => item.ParentExecutionQueueItemId.HasValue)
            .Select(item => item.ParentExecutionQueueItemId!.Value).ToList();
        if (preparations.Length > 0)
            originIds.AddRange((await queue.Where(item => !item.IsDeleted && preparations.Contains(item.Id)).ToArrayAsync(ct))
                .Select(ScheduledLogicalAccountPreparation.ReadNoticeOriginId));
        if (originIds.Count == 0) return [];
        return await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, originIds.Distinct().ToArray())
            .AsNoTracking().IgnoreQueryFilters().Where(item => !item.IsDeleted).ToArrayAsync(ct);
    }

    internal static async Task<bool> IsIncludedAccountPreparationAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var origins = await ReadAccountPreparationOriginsAsync(db, [task], ct);
        if (origins.Length == 0) return false;
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, origins, ct);
        // La propuesta de Cuenta conserva gobierno y auditoría propios. Su resultado
        // pertenece al cambio que registró la necesidad, también fuera de Organización.
        return ancestors.Values.Any(item => OrganizationalNoticeMetadata.Read(item) is not null
            || GovernedExecutionQueueJobTypes.Contains(item.JobType)
            || IndependentProcessNotice.IsAuthorization(item));
    }

    private static async Task<long[]> ReadAccountApplicationDependenciesAsync(SataxisDbContext db, long personId, long[] causeIds, CancellationToken ct)
        => await ReadAccountApplicationDependenciesAsync(db, [personId], causeIds, ct);

    private static async Task<long[]> ReadAccountApplicationDependenciesAsync(SataxisDbContext db, long[] personIds, long[] causeIds, CancellationToken ct)
    {
        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        var scope = await queue.Where(item => !item.IsDeleted && causeIds.Contains(item.Id)
            && (item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                || item.JobType == ExecutionQueueTypes.LogicalAccountRequirement)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => causeIds.Contains(entry.Property(item => item.Id).CurrentValue)
                     && (entry.Entity.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                         || entry.Entity.JobType == ExecutionQueueTypes.LogicalAccountRequirement)
                     && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            scope.RemoveAll(item => item.PublicId == entry.Entity.PublicId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) scope.Add(entry.Entity);
        }
        // Resolver la necesidad puede terminar al crear la propuesta, antes de aplicarla.
        // La referencia explícita conserva esa dependencia aunque esté en otro árbol.
        var applicationIds = scope.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement)
            .Select(item => JsonSerializer.Deserialize<LogicalAccountAutomationResult>(item.ResultJson)?.ApprovalTaskId)
            .OfType<Guid>().Distinct().ToArray();
        var referenced = applicationIds.Length == 0 ? [] : await queue.Where(item => !item.IsDeleted && applicationIds.Contains(item.PublicId)).ToListAsync(ct);
        var applications = referenced.ToDictionary(item => item.Id);
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => applicationIds.Contains(entry.Entity.PublicId)
                     && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var id = entry.Property(item => item.Id).CurrentValue;
            applications.Remove(id);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) applications[id] = entry.Entity;
        }
        // La selección manual no necesita una tarea de automatización. Buscar sólo
        // propuestas de esta Persona posteriores a las necesidades del tramo y unir
        // por sus CauseIds, nunca por coincidencia de Persona o de Cuenta solamente.
        var registrations = scope.Where(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && item.EntityType == nameof(AccessDeviation)).ToArray();
        if (registrations.Length > 0)
        {
            var registrationIds = registrations.Select(item => item.PublicId).ToHashSet();
            var since = registrations.Min(item => item.CreatedAt);
            var saved = await queue.Where(item => !item.IsDeleted && item.EntityType == nameof(Person) && item.EntityId.HasValue && personIds.Contains(item.EntityId.Value)
                && item.JobType == ExecutionQueueTypes.AccessModelReconciliation && item.CreatedAt >= since
                && item.PayloadJson.Contains(ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant)).ToListAsync(ct);
            var candidates = saved.Select(item => (Item: item, Id: item.Id)).ToList();
            foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => entry.Entity.EntityType == nameof(Person)
                         && entry.Entity.EntityId.HasValue && personIds.Contains(entry.Entity.EntityId.Value) && entry.Entity.JobType == ExecutionQueueTypes.AccessModelReconciliation
                         && entry.Entity.CreatedAt >= since && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                candidates.RemoveAll(candidate => candidate.Item.PublicId == entry.Entity.PublicId);
                if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted)
                    candidates.Add((entry.Entity, entry.Property(item => item.Id).CurrentValue));
            }
            var latest = new Dictionary<Guid, (ExecutionQueueItem Item, long Id)>();
            foreach (var candidate in candidates.OrderBy(candidate => candidate.Item.CreatedAt).ThenBy(candidate => candidate.Id))
                foreach (var cause in ApplicationConnectorAccountRecipientAccessService.ReadPreparationCauses(candidate.Item).CauseIds.Where(registrationIds.Contains))
                    latest[cause] = candidate;
            foreach (var application in applications.ToArray())
            {
                var causes = ApplicationConnectorAccountRecipientAccessService.ReadPreparationCauses(application.Value).CauseIds
                    .Where(registrationIds.Contains).ToArray();
                if (causes.Length > 0 && causes.All(cause => latest.TryGetValue(cause, out var selected) && selected.Id != application.Key))
                    applications.Remove(application.Key);
            }
            foreach (var selected in latest.Values) applications[selected.Id] = selected.Item;
        }
        return applications.Keys.ToArray();
    }
    private static async Task<bool> HasPendingAccountRequirementsAsync(SataxisDbContext db, long[] scopeIds, CancellationToken ct)
    {
        var rows = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, scopeIds).AsNoTracking().IgnoreQueryFilters().ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => scopeIds.Contains(x.Property(row => row.Id).CurrentValue)
                     && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            rows.RemoveAll(x => x.PublicId == entry.Entity.PublicId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) rows.Add(entry.Entity);
        }
        var registrations = rows.Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && x.EntityType == nameof(AccessDeviation) && x.EntityId.HasValue).ToArray();
        var ids = registrations.Select(x => x.EntityId!.Value).Distinct().ToArray();
        if (ids.Length == 0) return false;
        var incidents = await db.AccessDeviations.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        foreach (var tracked in db.ChangeTracker.Entries<AccessDeviation>().Where(x => ids.Contains(x.Entity.Id)))
        {
            incidents.RemoveAll(x => x.Id == tracked.Entity.Id);
            if (tracked.State != EntityState.Deleted) incidents.Add(tracked.Entity);
        }
        foreach (var registration in registrations.Where(registration => incidents.Any(x => x.Id == registration.EntityId
                     && !x.IsDeleted && x.Status is AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview)))
        {
            // Un fallo terminal de su preparación cierra ese intento; la incidencia
            // y su canal accionable se conservan para una recuperación posterior.
            var resolverId = FormalLogicalAccountCause.AutomationId(registration.PublicId);
            if (rows.Any(x => x.PublicId == resolverId && x.Status is ExecutionQueueStatuses.Failed
                    or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)) continue;
            var applications = rows.Where(x => ApplicationConnectorAccountRecipientAccessService.ReadPreparationCauses(x)
                .CauseIds.Contains(registration.PublicId)).ToArray();
            if (applications.Any(x => x.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)) continue;
            return true;
        }
        return false;
    }

}
