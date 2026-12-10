using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonDefinitionContinuation
{
    internal const string Source = "SATAxis.PersonDefinition";

    internal static Task<ExecutionQueueItem> EnqueueExclusionAsync(SataxisDbContext db, long personId,
        DateTimeOffset at, PolicyAccessReconciliationScope scope, string reason, Guid? assignmentId, CancellationToken ct) =>
        RegisterAsync(db, nameof(Person), personId, personId, at, scope, reason, null, ct,
            ExecutionOperationTypes.UpdateAttributes, exclusionAssignmentId: assignmentId);
    internal const string AgileValidityEditSource = "SATAxis.AgileAssignmentValidityEdit";

    internal static async Task<ExecutionQueueItem> EnqueueAsync(SataxisDbContext db, string entityType, long entityId,
        long personId, DateTimeOffset effectiveAt, PolicyAccessReconciliationScope scope, string reason,
        long? parentId, CancellationToken ct, string operationType = ExecutionOperationTypes.AssignRelation,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null)
    {
        scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, ct);
        var selectAccounts = scope.ReconcileAccountSelection || operationType == ExecutionOperationTypes.AssignRelation
            && entityType is nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment);
        scope = scope with { ReconcileAccountSelection = selectAccounts, ReconcileRemovedTargets = false, RemovedRequestedTechnicalRoleIds = [],
            RemovedTechnicalRoleIds = [], RemovedTechnicalPermissionIds = [], GrantTechnicalRoleIds = scope.TechnicalRoleIds,
            GrantTechnicalPermissionIds = scope.TechnicalPermissionIds };
        return await RegisterAsync(db, entityType, entityId, personId, effectiveAt, scope, reason, parentId, ct, operationType, accountDecisions: accountDecisions);
    }

    internal static Task<ExecutionQueueItem> EnqueueAgileValidityEditAsync(SataxisDbContext db, ExecutionQueueItem authorization,
        long assignmentId, long personId, DateTimeOffset effectiveAt, PolicyAccessReconciliationScope scope, CancellationToken ct,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null)
        => RegisterAsync(db, nameof(PersonAgileRoleAssignment), assignmentId, personId, effectiveAt, scope, string.Empty,
            authorization.Id, ct, ExecutionOperationTypes.UpdateAttributes, authorization, accountDecisions);

    private static async Task<ExecutionQueueItem> RegisterAsync(SataxisDbContext db, string entityType, long entityId,
        long personId, DateTimeOffset effectiveAt, PolicyAccessReconciliationScope scope, string reason,
        long? parentId, CancellationToken ct, string operationType, ExecutionQueueItem? destinationAuthority = null,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null, Guid? exclusionAssignmentId = null)
    {
        OperationReasonContinuation? inheritedReason = null;
        var requesterId = db.CurrentActorId;
        if (parentId.HasValue)
        {
            var parent = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.Id == parentId.Value && !item.IsDeleted)
                .Select(item => new { item.PublicId, item.PayloadJson, item.RequestedBySysUserId }).SingleAsync(ct);
            inheritedReason = OperationReasonContinuation.FromPayload(parent.PayloadJson, parent.PublicId);
            requesterId = parent.RequestedBySysUserId;
        }
        var group = db.PersonDefinitionExecution?.IntegralAccountGroupId;
        accountDecisions ??= db.PersonDefinitionExecution?.IntegralAccountDecisions;
        var now = DateTimeOffset.UtcNow;
        var result = new Dictionary<string, object?>();
        WorkerDispatchMetadata.WriteToResult(result, WorkerDispatchMetadata.Create(WorkerDispatchGroups.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchStatuses.Queued, string.Empty,
            "Continuación técnica de una definición de Identidad ya aplicada.", 0, 0, now));
        var queue = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = operationType,
            EntityType = entityType, EntityId = entityId, ParentExecutionQueueItemId = parentId,
            Status = effectiveAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued,
            AvailableAt = effectiveAt > now ? effectiveAt : now, MaxAttempts = 3,
            RequestSource = destinationAuthority is null ? Source : AgileValidityEditSource, RequestedBySysUserId = requesterId,
            CorrelationId = (group ?? Guid.NewGuid()).ToString("N"),
            ProgressMessage = "Asignación aplicada, pendiente de reconciliación técnica.",
            PayloadJson = JsonSerializer.Serialize(new { entityType, entityId, personIds = new[] { personId },
                operationType, execute = true, dryRun = false, reason = inheritedReason?.Reason ?? reason,
                reasonContext = inheritedReason?.Context, logicalAccountDecisions = accountDecisions, integralAccountGroupId = group,
                exclusionAssignmentId }),
            ResultJson = JsonSerializer.Serialize(result) };
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, entityId,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write(queue.ResultJson);
        if (destinationAuthority is not null) TemporalAccessDestinationBinding.Copy(destinationAuthority, queue, required: true);
        queue = await ExecutionQueueModelRegistration.RegisterNewAsync(db, queue, [personId], null, "{}", ct);
        db.PersonDefinitionExecution?.ContinuationTaskIds.Add(queue.Id);
        if (destinationAuthority is null) await TemporalAccessDestinationBinding.CaptureAsync(db, queue, ct);
        if (!group.HasValue)
            await ScheduledLogicalAccountPreparation.EnqueueAsync(db, queue, accountDecisions, ct);
        if (entityType == nameof(PersonOrganizationalAssignment))
            await OrganizationalNoticeService.CaptureAsync(db, queue, "Assignment", entityId, effectiveAt, ct,
                authorizingTaskId: parentId);
        return queue;
    }
}
