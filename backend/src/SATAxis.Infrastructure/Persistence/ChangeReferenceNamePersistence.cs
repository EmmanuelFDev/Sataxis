using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static class ChangeReferenceNamePersistence
{
    internal static async Task PrepareAsync(SataxisDbContext db, CancellationToken ct)
    {
        var data = new EfApplicationDataSession(db);
        var proposals = new List<(ExecutionQueueItem Item, ChangeReferenceNames Names, ChangeReferenceNames.Reference[] References)>();
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => x.State == EntityState.Added
            || (x.Entity.ChangeReferenceNamesJson == "{}" && x.Property(x => x.PayloadJson).IsModified
                && ModelChangeReviewProjection.IsMovementTransition(x.Entity))).ToArray())
        {
            var item = entry.Entity;
            var payload = ChangeReferenceNames.Parse(item.PayloadJson);
            var before = ReadJson(payload, "beforeJson");
            var after = ReadJson(payload, "afterJson");
            var definition = ReadJson(payload, "modelDefinitionJson");
            var transition = await ModelChangeReviewProjection.ReadTransitionAsync(db, item, payload, ct);
            if (ModelChangeReviewProjection.IsMovementTransition(item) && transition is null) continue;
            var names = ChangeReferenceNames.Read(item.ChangeReferenceNamesJson);
            if (transition is not null && item.ParentExecutionQueueItemId is { } parentId)
            {
                var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [parentId]).AsNoTracking()
                    .Select(x => x.ChangeReferenceNamesJson).SingleAsync(ct);
                names = ChangeReferenceNames.Read(parent);
            }
            proposals.Add((item, names, await ModelReferencesAsync(db, item, before, after, definition, payload, transition, ct)));
        }
        var proposalNames = await ChangeReferenceNames.Empty.CaptureMissingAsync(data,
            proposals.SelectMany(x => x.References.Where(reference => !x.Names.Contains(reference))), ct);
        foreach (var proposal in proposals)
            proposal.Item.ChangeReferenceNamesJson = proposal.Names.Select(proposal.References, proposalNames).Write();

        foreach (var entry in db.ChangeTracker.Entries<AccessChangeEntitySnapshot>()
            .Where(x => x.State == EntityState.Added).ToArray())
        {
            var snapshot = entry.Entity;
            var item = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.Id == snapshot.ExecutionQueueItemId)
                ?? await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [snapshot.ExecutionQueueItemId]).AsNoTracking().SingleOrDefaultAsync(ct);
            if (item is null) continue;
            var payload = ChangeReferenceNames.Parse(item.PayloadJson);
            var references = await ModelReferencesAsync(db, item,
                ChangeReferenceNames.Parse(snapshot.BeforeJson), ChangeReferenceNames.Parse(snapshot.AfterJson),
                ReadJson(payload, "modelDefinitionJson"), payload, null, ct);
            snapshot.ChangeReferenceNamesJson = (await ChangeReferenceNames.Read(item.ChangeReferenceNamesJson)
                .CaptureMissingAsync(data, references, ct)).Write();
        }

        var accesses = db.ChangeTracker.Entries<AccessRemediationTask>()
            .Where(x => x.State == EntityState.Added || x.Property(x => x.PersonId).IsModified || x.Property(x => x.AccountId).IsModified
                || x.Property(x => x.TechnicalRoleId).IsModified || x.Property(x => x.TechnicalPermissionId).IsModified
                || x.Property(x => x.BusinessApplicationId).IsModified || x.Property(x => x.ConnectorId).IsModified)
            .Select(x => (Task: x.Entity, References: AccessReferences(x.Entity), Names: ChangeReferenceNames.Read(x.Entity.ChangeReferenceNamesJson)))
            .ToArray();
        var captured = await ChangeReferenceNames.Empty.CaptureMissingAsync(data,
            accesses.SelectMany(x => x.References.Where(reference => !x.Names.Contains(reference))), ct);
        foreach (var access in accesses)
            access.Task.ChangeReferenceNamesJson = access.Names.Select(access.References, captured).Write();

        foreach (var entry in db.ChangeTracker.Entries<AuditLog>().Where(x => x.State == EntityState.Added).ToArray())
        {
            var log = entry.Entity;
            var before = ChangeReferenceNames.Parse(log.OldValuesJson);
            var after = ChangeReferenceNames.Parse(log.NewValuesJson);
            var names = ChangeReferenceNames.Read(log.ChangeReferenceNamesJson);
            if (log.TargetEntityType == nameof(PersonOrganizationalAssignment) && log.Action == ExecutionOperationTypes.Move
                && ModelChangeReviewProjection.Property(after, "movementId") is { ValueKind: JsonValueKind.String } id
                && id.TryGetGuid(out var movementId))
            {
                var proposal = await (from movement in db.PersonOrganizationalMovements.AsNoTracking()
                    join assignment in db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                        on movement.SourceAssignmentId equals assignment.Id
                    join task in ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking() on movement.PreparationQueueItemId equals task.Id
                    join snapshot in db.AccessChangeEntitySnapshots.AsNoTracking() on task.Id equals snapshot.ExecutionQueueItemId into snapshots
                    from snapshot in snapshots.DefaultIfEmpty()
                    where movement.PublicId == movementId && assignment.PublicId == log.TargetEntityPublicId
                    select snapshot == null ? task.ChangeReferenceNamesJson : snapshot.ChangeReferenceNamesJson).SingleOrDefaultAsync(ct);
                if (proposal is not null) names = ChangeReferenceNames.Read(proposal);
            }
            var auditReferences = ChangeReferenceNames.ReferencesIn(before)
                .Concat(ChangeReferenceNames.ReferencesIn(after)).ToList();
            if (ChangeReferenceNames.TargetByPublicId(log.TargetEntityType, log.TargetEntityPublicId) is { } targetReference)
                auditReferences.Add(targetReference);
            log.ChangeReferenceNamesJson = (await names.CaptureMissingAsync(data, auditReferences, ct)).Write();
        }
    }

    private static ChangeReferenceNames.Reference[] AccessReferences(AccessRemediationTask task)
    {
        return
        [
            ChangeReferenceNames.Reference.For<Person>(task.PersonId),
            ChangeReferenceNames.Reference.For<Account>(task.AccountId),
            ChangeReferenceNames.Reference.For<TechnicalRole>(task.TechnicalRoleId),
            ChangeReferenceNames.Reference.For<TechnicalPermission>(task.TechnicalPermissionId),
            ChangeReferenceNames.Reference.For<BusinessApplication>(task.BusinessApplicationId),
            ChangeReferenceNames.Reference.For<Connector>(task.ConnectorId)
        ];
    }

    private static async Task<ChangeReferenceNames.Reference[]> ModelReferencesAsync(SataxisDbContext db, ExecutionQueueItem item,
        JsonElement before, JsonElement after, JsonElement definition, JsonElement payload,
        ModelChangeReviewProjection.TransitionReview? transition, CancellationToken ct)
    {
        var references = ChangeReferenceNames.ReferencesIn(before).Concat(ChangeReferenceNames.ReferencesIn(after))
            .Concat(ChangeReferenceNames.ReferencesIn(definition)).ToList();
        var entityType = item.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal)
            ? item.EntityType["AgileExpiration:".Length..] : item.EntityType;
        if (ChangeReferenceNames.Target(entityType, item.EntityId) is { } target)
            references.Add(target);
        if (transition is not null)
            references.Add(ChangeReferenceNames.Reference.For<Person>(transition.PersonId));
        var baseline = before.ValueKind == JsonValueKind.Object && before.EnumerateObject().Any() ? before : after;
        if (entityType == nameof(AccessPolicyException))
        {
            var itemId = Id(baseline, "certificationItemId");
            var deviationId = Id(baseline, "accessDeviationId");
            var access = itemId.HasValue ? await db.CertificationItems.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == itemId).Select(x => new { x.PersonId, x.TechnicalRoleId, x.TechnicalPermissionId })
                .SingleOrDefaultAsync(ct) : null;
            access ??= deviationId.HasValue ? await db.AccessDeviations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == deviationId).Select(x => new { x.PersonId, x.TechnicalRoleId, x.TechnicalPermissionId })
                .SingleOrDefaultAsync(ct) : null;
            if (access is not null)
            {
                references.Add(ChangeReferenceNames.Reference.For<Person>(access.PersonId));
                references.Add(ChangeReferenceNames.Reference.For<TechnicalRole>(access.TechnicalRoleId));
                references.Add(ChangeReferenceNames.Reference.For<TechnicalPermission>(access.TechnicalPermissionId));
            }
        }
        var variant = ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(payload, "operationVariant"));
        var movement = transition?.Movement ?? await ModelChangeReviewProjection.ReadMovementAsync(db, item, variant, definition, baseline, ct);
        if (movement is not null)
        {
            references.Add(ChangeReferenceNames.Reference.For<OrganizationUnitPosition>(movement.OriginId));
            references.Add(ChangeReferenceNames.Reference.For<OrganizationUnitPosition>(movement.DestinationId));
        }
        return references.ToArray();
    }

    private static JsonElement ReadJson(JsonElement payload, string field)
        => ChangeReferenceNames.Parse(ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(payload, field)));

    private static long? Id(JsonElement snapshot, string field)
        => ModelChangeReviewProjection.Property(snapshot, field) is { ValueKind: JsonValueKind.Number } value
            && value.TryGetInt64(out var id) ? id : null;
}
