using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    private static async Task<HashSet<long>> ReadUnstartedAssignmentContinuationsAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyDictionary<long, ExecutionQueueItem> known, CancellationToken ct)
    {
        if (proposal.EntityType != nameof(PersonOrganizationalAssignment)
            || proposal.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle
            || proposal.OperationType != ExecutionOperationTypes.Delete
            || proposal.OperationVariant != PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation) return [];

        var direct = known.Values.Where(x => x.EntityType == nameof(PersonOrganizationalAssignment)
            && x.EntityId == proposal.EntityId && Pending.Contains(x.Status)
            && x.Attempts == 0 && !x.StartedAt.HasValue
            && x.Status is ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Paused).ToArray();
        var transitions = direct.Where(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation)
            .Select(x => x.Id).ToHashSet();
        var cancellable = new HashSet<long>(transitions);
        AddOwnPreparations(direct, transitions, cancellable);
        if (transitions.Count == 0) return cancellable;

        // La propuesta de alta aplicada conserva la cadena de las transiciones.
        // Sólo se libera su referencia cuando todas las transiciones activas se
        // encuentran entre las que esta cancelación puede retirar.
        var personId = await db.PersonOrganizationalAssignments.AsNoTracking()
            .Where(x => x.Id == proposal.EntityId).Select(x => (long?)x.PersonId).SingleOrDefaultAsync(ct);
        foreach (var rootId in direct.Where(x => transitions.Contains(x.Id) && x.ParentExecutionQueueItemId.HasValue)
            .Select(x => x.ParentExecutionQueueItemId!.Value).Distinct())
        {
            if (!known.TryGetValue(rootId, out var root) || root.Status != ExecutionQueueStatuses.Completed
                || root.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle || root.EntityType != nameof(Person)
                || root.EntityId != personId || root.OperationType != ExecutionOperationTypes.AssignRelation)
                continue;
            try
            {
                using var payload = JsonDocument.Parse(root.PayloadJson);
                if (payload.RootElement.ValueKind != JsonValueKind.Object
                    || !payload.RootElement.TryGetProperty("operationVariant", out var variant)
                    || variant.ValueKind != JsonValueKind.String
                    || variant.GetString() != PersonDefinitionModelCommand.OrganizationalAssignment)
                    continue;
            }
            catch (JsonException) { continue; }
            if (known.Values.Any(x => Pending.Contains(x.Status) && DescendsFrom(x, rootId, known) && !cancellable.Contains(x.Id)))
                continue;
            if (await db.AccessChangeEntitySnapshots.AsNoTracking().AnyAsync(x => !x.IsDeleted
                && x.ExecutionQueueItemId == rootId && x.EntityId == personId && x.AppliedAt.HasValue, ct))
                cancellable.Add(rootId);
        }
        return cancellable;
    }

    private static async Task<HashSet<long>> ReadUnstartedMovementContinuationsAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyDictionary<long, ExecutionQueueItem> known, CancellationToken ct)
    {
        if (proposal.EntityType != nameof(PersonOrganizationalAssignment)
            || proposal.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle
            || proposal.OperationVariant != OrganizationalPlanOperations.CancelMovement
            || proposal.OperationType != ExecutionOperationTypes.UpdateAttributes
            || proposal.ModelDefinitionJson is null) return [];

        var definition = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(proposal.ModelDefinitionJson, Json);
        if (definition?.MovementId is not long movementId) return [];
        var movement = await db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == movementId && x.TargetAssignmentId == proposal.EntityId
            && x.CancelledAt == null && x.CompensatedAt == null, ct);
        if (movement is null || !known.TryGetValue(movement.PreparationQueueItemId, out var applied)
            || applied.Status != ExecutionQueueStatuses.Completed || applied.EntityId != movement.SourceAssignmentId
            || applied.EntityType != nameof(PersonOrganizationalAssignment)
            || applied.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle
            || applied.OperationType != ExecutionOperationTypes.Move) return [];

        var pending = known.Values.Where(x => Pending.Contains(x.Status) && DescendsFrom(x, applied.Id, known)).ToArray();
        var direct = pending.Where(x => x.ParentExecutionQueueItemId == applied.Id
            && x.EntityType == nameof(PersonOrganizationalAssignment)
            && (x.EntityId == movement.TargetAssignmentId || x.EntityId == movement.ReturnAssignmentId)
            && x.Attempts == 0 && !x.StartedAt.HasValue
            && x.Status is ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Paused).ToArray();
        var transitions = direct.Where(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && x.OperationType == ExecutionOperationTypes.Move).Select(x => x.Id).ToHashSet();
        if (transitions.Count == 0) return [];

        var cancellable = new HashSet<long>(transitions);
        AddOwnPreparations(direct, transitions, cancellable);
        // El plan aplicado conserva la reserva si algún trabajo propio ya empezó o queda fuera de la cancelación.
        if (pending.Any(x => !cancellable.Contains(x.Id))) return [];
        if (!await db.AccessChangeEntitySnapshots.AsNoTracking().AnyAsync(x => !x.IsDeleted
            && x.ExecutionQueueItemId == applied.Id && x.EntityId == movement.SourceAssignmentId && x.AppliedAt.HasValue, ct)) return [];
        cancellable.Add(applied.Id);
        return cancellable;
    }

    private static void AddOwnPreparations(ExecutionQueueItem[] direct, HashSet<long> transitions, HashSet<long> cancellable)
    {
        foreach (var task in direct.Where(x => x.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
            && x.RequestSource == ScheduledLogicalAccountPreparation.Source))
        {
            if (transitions.Contains(ScheduledLogicalAccountPreparation.ReadNoticeOriginId(task))) cancellable.Add(task.Id);
        }
    }
}
