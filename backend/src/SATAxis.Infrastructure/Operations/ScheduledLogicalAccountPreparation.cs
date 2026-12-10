using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class ScheduledLogicalAccountPreparation
{
    internal const string Source = "SATAxis.ScheduledLogicalAccountPreparation";
    private const string PreparedSource = "SATAxis.PreparedLogicalAccount";

    internal static async Task<long[]> NoticeDependenciesAsync(SataxisDbContext db, ExecutionQueueItem origin, CancellationToken ct)
    {
        // La preparación es hermana de la transición. Sólo su OriginId acredita la dependencia.
        var candidates = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted && item.RequestSource == Source && item.EntityType == origin.EntityType
                && item.EntityId == origin.EntityId).Select(item => new { item.Id, item.PayloadJson }).ToArrayAsync(ct);
        return candidates.Where(item => JsonSerializer.Deserialize<PreparationRequest>(item.PayloadJson)?.OriginId == origin.Id)
            .Select(item => item.Id).ToArray();
    }

    internal static long ReadNoticeOriginId(ExecutionQueueItem preparation)
    {
        if (preparation.RequestSource != Source || preparation.JobType != ExecutionQueueTypes.ResolveLogicalAccountRequirement)
            throw new InvalidOperationException("La tarea no corresponde a una preparación programada de Cuenta.");
        return JsonSerializer.Deserialize<PreparationRequest>(preparation.PayloadJson)?.OriginId
            ?? throw new InvalidOperationException("La preparación de Cuenta no conserva su operación de origen.");
    }

    internal static async Task EnqueueAsync(SataxisDbContext db, ExecutionQueueItem origin,
        IReadOnlyList<AcceptedLogicalAccountDecision>? decisions, CancellationToken ct, long? agileApprovalId = null)
    {
        if (origin.Status != ExecutionQueueStatuses.Scheduled || !FormalLogicalAccountCause.Supports(origin) || decisions is null)
            return;
        foreach (var decision in decisions.Where(row => row.Mode is LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Reuse))
        {
            var target = new PreparationRequest(origin.Id, decision.ApplicationId, decision.ConnectorId, origin.AvailableAt);
            var id = Id(origin.PublicId, target);
            if (await ExecutionQueueDependencyQuery.ReadCommitted(db).AnyAsync(item => item.PublicId == id, ct)) continue;
            db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                PublicId = id, RequestSource = Source, QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement, OperationType = ExecutionOperationTypes.Create,
                OperationVersion = FormalLogicalAccountCause.Version, EntityType = origin.EntityType, EntityId = origin.EntityId,
                ParentExecutionQueueItemId = agileApprovalId ?? origin.ParentExecutionQueueItemId, Status = ExecutionQueueStatuses.Queued,
                AvailableAt = DateTimeOffset.UtcNow, MaxAttempts = 3, CorrelationId = origin.CorrelationId,
                PayloadJson = JsonSerializer.Serialize(target),
                ProgressMessage = "Preparación de Cuenta lógica para una vigencia futura autorizada."
            });
        }
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<PreparationAuthority?> ReadAuthorityAsync(SataxisDbContext db, long taskId, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId]).AsNoTracking()
            .SingleAsync(item => item.RequestSource == Source && item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                && item.OperationVersion == FormalLogicalAccountCause.Version && !item.IsDeleted
                && (item.Status == ExecutionQueueStatuses.Running || item.Status == ExecutionQueueStatuses.Completed), ct);
        var requested = JsonSerializer.Deserialize<PreparationRequest>(task.PayloadJson)
            ?? throw new InvalidOperationException("La preparación no conserva su destino autorizado.");
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [requested.OriginId]).AsNoTracking().SingleOrDefaultAsync(ct);
        if (origin is null || origin.IsDeleted || origin.Status is not (ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Queued
            or ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed))
            return null;
        var assignmentType = FormalLogicalAccountCause.ReadAssignmentType(origin);
        if (assignmentType is not (nameof(PersonOrganizationalAssignment) or nameof(PersonAgileRoleAssignment))
            || task.PublicId != Id(origin.PublicId, requested) || task.EntityType != origin.EntityType || task.EntityId != origin.EntityId)
            throw new InvalidOperationException("La preparación no corresponde al cambio organizativo aplicado.");
        var approvalId = task.ParentExecutionQueueItemId;
        if (approvalId is long parentId && !await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [parentId])
            .AnyAsync(item => !item.IsDeleted && item.Status == ExecutionQueueStatuses.Completed, ct))
            return null;
        var personId = assignmentType == nameof(PersonAgileRoleAssignment)
            ? await ReadAgilePersonAsync(db, origin, requested, approvalId, ct)
            : await ReadFormalPersonAsync(db, origin, requested, approvalId, ct);
        if (!personId.HasValue) return null;
        using var payload = JsonDocument.Parse(origin.PayloadJson);
        var decision = payload.RootElement.GetProperty("logicalAccountDecisions").Deserialize<AcceptedLogicalAccountDecision[]>()!
            .SingleOrDefault(row => row.ApplicationId == requested.ApplicationId && row.ConnectorId == requested.ConnectorId);
        if (decision?.Mode is not (LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Reuse))
            throw new InvalidOperationException("La propuesta organizativa no autorizó preparar esa Cuenta.");
        var target = await db.BusinessApplicationConnectors.AsNoTracking()
            .Where(row => row.BusinessApplication.PublicId == requested.ApplicationId && row.Connector.PublicId == requested.ConnectorId)
            .Select(row => new { row.Id, row.BusinessApplicationId, row.ConnectorId, row.Connector.TechnicalConnectionId }).SingleOrDefaultAsync(ct);
        if (target is null) return null;
        long? lateIncidentId = null;
        if (origin.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed)
        {
            var registration = (await FormalLogicalAccountCause.ReadPendingAsync(db, personId.Value, target.Id, ct))
                .SingleOrDefault(item => item.ParentExecutionQueueItemId == origin.Id);
            if (registration is null || !(await FormalLogicalAccountCause.Read(registration).ReadEffectiveScopeAsync(db, origin, null, ct)).HasTechnicalTargets)
                return null;
            lateIncidentId = registration.EntityId;
        }
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
        if (checkpoint is null || checkpoint.EntityId != origin.EntityId || !checkpoint.PersonScopes.TryGetValue(personId.Value, out var approved))
            throw new InvalidOperationException("La vigencia no conserva los destinos técnicos autorizados.");
        var current = await new LogicalAccountRequirementPlanner(db)
            .ReadCurrentAssignmentGrantTargetsAsync(personId.Value, assignmentType, origin.EntityId!.Value, requested.EffectiveAt, ct);
        var roles = current.TechnicalRoleIds.Intersect(approved.GrantTechnicalRoleIds ?? approved.TechnicalRoleIds).ToArray();
        var permissions = current.TechnicalPermissionIds.Intersect(approved.GrantTechnicalPermissionIds ?? approved.TechnicalPermissionIds).ToArray();
        roles = await db.TechnicalRoles.AsNoTracking().Where(row => roles.Contains(row.Id)
            && row.BusinessApplicationId == target.BusinessApplicationId && row.ConnectorId == target.ConnectorId)
            .Select(row => row.Id).OrderBy(id => id).ToArrayAsync(ct);
        permissions = await db.TechnicalPermissions.AsNoTracking().Where(row => permissions.Contains(row.Id)
            && row.BusinessApplicationId == target.BusinessApplicationId && row.ConnectorId == target.ConnectorId)
            .Select(row => row.Id).OrderBy(id => id).ToArrayAsync(ct);
        if (roles.Length == 0 && permissions.Length == 0) return null;
        await TemporalAccessDestinationBinding.RequireUnchangedAsync(db, origin.ResultJson, new([], roles, permissions), ct, "preparación anticipada de Cuenta");
        return new(task, origin, personId.Value, target.Id, target.ConnectorId, target.TechnicalConnectionId,
            roles, permissions, decision, lateIncidentId);
    }

    private static async Task<long?> ReadFormalPersonAsync(SataxisDbContext db, ExecutionQueueItem origin,
        PreparationRequest requested, long? approvalId, CancellationToken ct)
    {
        if (approvalId != origin.ParentExecutionQueueItemId)
            throw new InvalidOperationException("La preparación no conserva la aprobación de la asignación formal.");
        var assignment = await db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .OperationallyEffectiveAt(db, requested.EffectiveAt).SingleOrDefaultAsync(row => row.Id == origin.EntityId, ct);
        return assignment is not null && assignment.ValidFrom == requested.EffectiveAt && !(assignment.ValidTo <= DateTimeOffset.UtcNow)
            ? assignment.PersonId : null;
    }

    private static async Task<long?> ReadAgilePersonAsync(SataxisDbContext db, ExecutionQueueItem origin,
        PreparationRequest requested, long? approvalId, CancellationToken ct)
    {
        if (PersonIntegralAccountRoutes.ReadGroupId(origin).HasValue)
        {
            if (approvalId != origin.ParentExecutionQueueItemId)
                throw new InvalidOperationException("La preparación no conserva la autorización del alta integral.");
            var integralAssignment = await AgileEffectiveAssignmentQuery.At(db, requested.EffectiveAt)
                .SingleOrDefaultAsync(row => row.Id == origin.EntityId, ct);
            return integralAssignment is null ? null : await ReadEffectiveAgilePersonAsync(db, integralAssignment, requested.EffectiveAt, ct);
        }

        if (!approvalId.HasValue || origin.RequestSource != "SATAxis.AgileValidity"
            || origin.EntityType != $"AgileActivation:{nameof(PersonAgileRoleAssignment)}:{requested.EffectiveAt.UtcTicks}"
            || !origin.ParentExecutionQueueItemId.HasValue)
            throw new InvalidOperationException("La preparación no conserva el inicio aprobado de la asignación Agile.");
        var approval = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [approvalId.Value]).AsNoTracking().SingleAsync(ct);
        var authorization = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [origin.ParentExecutionQueueItemId.Value]).AsNoTracking()
            .SingleOrDefaultAsync(item => !item.IsDeleted && item.RequestSource == "SATAxis.AgileValidityAuthorization"
                && item.EntityType == $"AgileStartAuthorization:{nameof(PersonAgileRoleAssignment)}:{requested.EffectiveAt.UtcTicks}"
                && item.EntityId == origin.EntityId && item.Status == ExecutionQueueStatuses.Completed, ct);
        var approvalPublicId = authorization is null ? null
            : JsonSerializer.Deserialize<AgileStartAuthority>(authorization.PayloadJson)?.AuthorizingTaskPublicId;
        if (approvalPublicId != approval.PublicId || approval.EntityId != origin.EntityId
            || AgileAssignmentAccountChoices.Read(approval)?.EffectiveStart != requested.EffectiveAt)
            throw new InvalidOperationException("La preparación no corresponde a la aprobación original de la asignación Agile.");

        var assignment = await AgileAssignmentAccountChoices.ReadAppliedAssignmentAsync(db, approval, ct);
        if (assignment is null || !AgileExpirationService.IsActiveAssignmentStatus(assignment.Status)) return null;
        return await ReadEffectiveAgilePersonAsync(db, assignment, requested.EffectiveAt, ct);
    }

    private static async Task<long?> ReadEffectiveAgilePersonAsync(SataxisDbContext db,
        PersonAgileRoleAssignment assignment, DateTimeOffset effectiveAt, CancellationToken ct)
    {
        var (_, validity) = await AgileEnterpriseService.ReadAssignmentValidityAsync(db, assignment, ct);
        return validity is { HasOverlap: true } && validity.Value.ValidFrom == effectiveAt
            && !(validity.Value.ValidTo <= DateTimeOffset.UtcNow) ? assignment.PersonId : null;
    }

    internal static async Task RecordAsync(SataxisDbContext db, PreparationAuthority authority, Account account, CancellationToken ct)
    {
        var recipient = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(link => link.PersonId == authority.PersonId && link.BusinessApplicationConnectorId == authority.RelationshipId
                && link.AccountTechnicalConnection.AccountId == account.Id)
            .Select(link => new { link.Id, link.AccountTechnicalConnectionId }).SingleAsync(ct);
        await RecordRecipientAsync(db, authority.Origin, authority.Task.PublicId, authority.PersonId, authority.RelationshipId,
            authority.ConnectorId, authority.ConnectionId, recipient.Id, recipient.AccountTechnicalConnectionId,
            account, authority.RoleIds, authority.PermissionIds, ct);
    }

    internal static async Task RecordRecipientAsync(SataxisDbContext db, ExecutionQueueItem origin, Guid evidenceId,
        long personId, long relationshipId, long connectorId, long connectionId, long recipientId, long identityId, Account account,
        long[] roleIds, long[] permissionIds, CancellationToken ct)
    {
        var evidence = new PreparationResult(personId, relationshipId, connectorId, connectionId,
            recipientId, identityId, account.Id, account.IdentityRevision, roleIds, permissionIds);
        var now = DateTimeOffset.UtcNow;
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            PublicId = FormalLogicalAccountCause.StableId(PreparedSource, evidenceId, "preparada"),
            RequestSource = PreparedSource, QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            OperationType = ExecutionOperationTypes.Create, OperationVersion = FormalLogicalAccountCause.Version,
            EntityType = nameof(Account), EntityId = account.Id, ParentExecutionQueueItemId = origin.Id,
            Status = ExecutionQueueStatuses.Completed, StartedAt = now, FinishedAt = now, ProgressPercent = 100,
            ProgressMessage = "Cuenta lógica y receptor disponibles para la evaluación de acceso.",
            PayloadJson = JsonSerializer.Serialize(evidence)
        });
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<PolicyAccessReconciliationScope> ReadPreparedScopeAsync(SataxisDbContext db, ExecutionQueueItem origin,
        long personId, PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        if (FormalLogicalAccountCause.ReadAssignmentType(origin) is not { } assignmentType || scope.AccountIds is null
            || origin.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            return scope;
        var siblings = await PersonIntegralAccountRoutes.ReadSiblingIdsAsync(db, origin, ct);
        var saved = await ExecutionQueueDependencyQuery.ReadCommittedForParents(db, [origin.Id, .. siblings]).AsNoTracking()
            .Where(item => item.RequestSource == PreparedSource && item.Status == ExecutionQueueStatuses.Completed && !item.IsDeleted)
            .Select(item => new { item.PayloadJson, item.ParentExecutionQueueItemId }).ToArrayAsync(ct);
        if (saved.Length == 0) return scope;
        var effective = await new LogicalAccountRequirementPlanner(db)
            .ReadCurrentAssignmentGrantTargetsAsync(personId, assignmentType, origin.EntityId!.Value, DateTimeOffset.UtcNow, ct);
        if (!effective.HasTechnicalTargets) return scope;
        var allowed = new List<PreparedAccountGrant>();
        foreach (var receipt in saved)
        {
            var prepared = JsonSerializer.Deserialize<PreparationResult>(receipt.PayloadJson)!;
            if (prepared.PersonId != personId) continue;
            var linked = await db.ApplicationConnectorAccountRecipients.AsNoTracking().AnyAsync(link =>
                link.Id == prepared.RecipientId && link.PersonId == personId && link.BusinessApplicationConnectorId == prepared.RelationshipId
                && link.BusinessApplicationConnector.ConnectorId == prepared.ConnectorId
                && link.BusinessApplicationConnector.Connector.TechnicalConnectionId == prepared.ConnectionId
                && link.AccountTechnicalConnectionId == prepared.IdentityId && !link.IsDeleted
                && !link.AccountTechnicalConnection.IsDeleted
                && link.AccountTechnicalConnection.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict
                && link.AccountTechnicalConnection.ConnectorId == prepared.ConnectorId
                && link.AccountTechnicalConnection.TechnicalConnectionId == prepared.ConnectionId
                && link.AccountTechnicalConnection.AccountId == prepared.AccountId
                && link.AccountTechnicalConnection.Account != null
                && link.AccountTechnicalConnection.Account.PersonId == personId
                && link.AccountTechnicalConnection.Account.IdentityRevision == prepared.IdentityRevision, ct);
            if (!linked) continue;
            var targets = receipt.ParentExecutionQueueItemId == origin.Id
                ? (prepared.RoleIds, prepared.PermissionIds)
                : await PersonIntegralAccountRoutes.ReadSharedRecipientTargetsAsync(db, origin, prepared.RelationshipId, ct);
            if (targets is not { } approved) continue;
            var roles = approved.Item1.Intersect(scope.GrantTechnicalRoleIds ?? scope.TechnicalRoleIds).Intersect(effective.TechnicalRoleIds).ToArray();
            var permissions = approved.Item2.Intersect(scope.GrantTechnicalPermissionIds ?? scope.TechnicalPermissionIds)
                .Intersect(effective.TechnicalPermissionIds).ToArray();
            if (roles.Length + permissions.Length > 0)
                allowed.Add(new(prepared.AccountId, prepared.RelationshipId, prepared.RecipientId, roles, permissions));
        }
        var grants = allowed.GroupBy(item => (item.AccountId, item.RelationshipId, item.RecipientId))
            .Select(group => new PreparedAccountGrant(group.Key.AccountId, group.Key.RelationshipId, group.Key.RecipientId,
                group.SelectMany(item => item.RoleIds).Distinct().ToArray(),
                group.SelectMany(item => item.PermissionIds).Distinct().ToArray())).ToArray();
        return scope with { PreparedAccounts = grants };
    }

    internal static Task<bool> HasPreparedAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var id = FormalLogicalAccountCause.StableId(PreparedSource, task.PublicId, "preparada");
        return ExecutionQueueDependencyQuery.ReadCommitted(db).AnyAsync(item => item.PublicId == id, ct);
    }

    private static Guid Id(Guid origin, PreparationRequest request)
        => FormalLogicalAccountCause.StableId(Source, origin, $"{request.ApplicationId:N}:{request.ConnectorId:N}");

    private sealed record AgileStartAuthority([property: System.Text.Json.Serialization.JsonPropertyName("authorizingTaskPublicId")]
        Guid? AuthorizingTaskPublicId);
    private sealed record PreparationRequest(long OriginId, Guid ApplicationId, Guid ConnectorId, DateTimeOffset EffectiveAt);
    private sealed record PreparationResult(long PersonId, long RelationshipId, long ConnectorId, long ConnectionId,
        long RecipientId, long IdentityId, long AccountId, Guid IdentityRevision, long[] RoleIds, long[] PermissionIds);

    internal sealed record PreparationAuthority(ExecutionQueueItem Task, ExecutionQueueItem Origin, long PersonId, long RelationshipId,
        long ConnectorId, long ConnectionId, long[] RoleIds, long[] PermissionIds, AcceptedLogicalAccountDecision Decision,
        long? LateIncidentId);
}
