using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeReviewProjection
{
    internal const string MovementTransitionOperation = "Reconciliar accesos de Unidad/Posición";

    internal sealed record TransitionReview(long PersonId, MovementReview Movement, bool IsReturn)
    {
        public string Operation => IsReturn ? "Reconciliar accesos del retorno" : "Reconciliar accesos del traslado";
        public string DateLabel => IsReturn ? "Fecha de transición del retorno" : "Fecha de transición del traslado";
    }

    internal static bool IsMovementTransition(ExecutionQueueItem item)
        => item.JobType == ExecutionQueueTypes.AccessModelReconciliation
           && item.OperationType == ExecutionOperationTypes.Move
           && item.EntityType == nameof(PersonOrganizationalAssignment);

    internal static async Task<TransitionReview?> ReadTransitionAsync(
        SataxisDbContext db, ExecutionQueueItem item, JsonElement payload, CancellationToken ct)
    {
        if (!IsMovementTransition(item)
            || item.ParentExecutionQueueItemId is not { } parentId
            || item.EntityId is not { } nextId
            || InternalId(payload, "movementId") is not { } movementId
            || InternalId(payload, "previousAssignmentId") is not { } previousId
            || MovementInstant(payload, "transitionAt") is not { } transitionAt
            || Property(payload, "isReturn") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } direction)
            return null;

        var isReturn = direction.GetBoolean();
        var transition = await (
            from movement in db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking()
            join previous in db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking() on previousId equals previous.Id
            join next in db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking() on nextId equals next.Id
            join parent in ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking() on parentId equals parent.Id
            where movement.Id == movementId
                && previous.PersonId == movement.PersonId && next.PersonId == movement.PersonId
                && parent.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                && parent.EntityType == nameof(PersonOrganizationalAssignment)
                && next.ValidFrom == transitionAt
                && (isReturn
                    ? previous.Id == movement.TargetAssignmentId && next.ContinuationOfAssignmentId == movement.SourceAssignmentId
                        && (parent.Id == movement.PreparationQueueItemId || parent.EntityId == previous.Id)
                    : previous.Id == movement.SourceAssignmentId && next.Id == movement.TargetAssignmentId
                        && parent.Id == movement.PreparationQueueItemId)
            select new
            {
                movement.PersonId,
                OriginId = previous.OrganizationUnitPositionId,
                DestinationId = next.OrganizationUnitPositionId,
                movement.RequestedReturnAt
            }).SingleOrDefaultAsync(ct);

        if (transition is null) return null;
        return new(transition.PersonId,
            new(transition.OriginId, transition.DestinationId, transitionAt,
                isReturn ? null : transition.RequestedReturnAt, IsManualReturn: false),
            isReturn);
    }
}
