using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    // Una vuelta reprogramada o recuperada tiene otra propuesta como padre.
    // En el orden sólo se adelanta a la transición que se va a retirar.
    internal static async Task<long?> PlannedReturnForOrderingAsync(SataxisDbContext db, ExecutionQueueItem command,
        PersonOrganizationalMovement movement, CancellationToken ct)
    {
        if (movement.ReturnAssignmentId is not long returnId) return null;
        var returns = await ExecutionQueueDependencyQuery.ReadCommitted(db)
            .AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && x.EntityId == returnId
                && x.EntityType == nameof(PersonOrganizationalAssignment) && x.OperationType == ExecutionOperationTypes.Move
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation && Pending.Contains(x.Status)).ToArrayAsync(ct);
        if (returns is not [var next] || !Unstarted(next) || next.ParentExecutionQueueItemId is not long parentId
            || parentId == movement.PreparationQueueItemId || parentId == command.Id) return null;
        var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [parentId])
            .AsNoTracking().IgnoreQueryFilters().SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == parentId, ct);
        if (parent is null) return null;
        var owned = await ReadPlannedReplacementAsync(db, ReadProposal(command),
            new Dictionary<long, ExecutionQueueItem> { [next.Id] = next, [parentId] = parent }, ct);
        return owned.Contains(next.Id) ? next.Id : null;
    }

    // Un cierre sustituye el retorno futuro. Deshacerlo sustituye sólo su
    // transición de cierre. El resto de la cadena conserva sus reservas.
    private static async Task<HashSet<long>> ReadPlannedReplacementAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyDictionary<long, ExecutionQueueItem> known, CancellationToken ct)
    {
        if (proposal.EntityType != nameof(PersonOrganizationalAssignment)
            || proposal.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle
            || proposal.ModelDefinitionJson is null) return [];
        var closing = proposal.OperationType == ExecutionOperationTypes.Delete && proposal.OperationVariant is null;
        if (!closing && (proposal.OperationType != ExecutionOperationTypes.UpdateAttributes
            || proposal.OperationVariant is not (OrganizationalPlanOperations.CancelClosure
                or OrganizationalPlanOperations.CancelReturn or OrganizationalPlanOperations.CompensateMovement))) return [];

        var close = closing ? JsonSerializer.Deserialize<OrganizationalClosureMovementPlan>(proposal.ModelDefinitionJson, Json) : null;
        var change = closing ? null : JsonSerializer.Deserialize<OrganizationalPlanCancellation>(proposal.ModelDefinitionJson, Json);
        var undo = proposal.OperationVariant == OrganizationalPlanOperations.CancelClosure;
        var target = await db.PersonOrganizationalAssignments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == proposal.EntityId, ct);
        if (target?.ValidTo is not DateTimeOffset at || proposal.PersonIds is not [var personId] || target.PersonId != personId) return [];

        long transitionEntity = target.Id;
        PersonOrganizationalMovement? movement = null;
        if (!undo)
        {
            var movementId = close?.MovementId ?? change?.MovementId;
            movement = await db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == movementId && x.TargetAssignmentId == target.Id && x.PersonId == personId && x.CancelledAt == null, ct);
            if (movement?.ReturnAssignmentId is not long returnId
                || (close?.MovementRowVersion ?? change?.MovementRowVersion) != Convert.ToBase64String(movement.RowVersion)
                || close is not null && close.ReturnAssignmentId != returnId
                || proposal.OperationVariant == OrganizationalPlanOperations.CompensateMovement && change?.OriginalReturnAssignmentId != returnId)
                return [];
            var returning = await db.PersonOrganizationalAssignments.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == returnId && x.PersonId == personId && x.ValidFrom == at && x.ContinuationOfAssignmentId == movement.SourceAssignmentId, ct);
            if (returning is null || close is not null && close.ReturnAssignmentRowVersion != Convert.ToBase64String(returning.RowVersion))
                return [];
            transitionEntity = returnId;
        }

        var candidates = known.Values.Where(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == transitionEntity
            && x.OperationType == (undo ? ExecutionOperationTypes.RemoveRelation : ExecutionOperationTypes.Move)
            && Pending.Contains(x.Status)).ToArray();
        if (candidates is not [var transition] || !Unstarted(transition)) return [];
        var parentId = transition.ParentExecutionQueueItemId ?? transition.Id;
        if (!known.TryGetValue(parentId, out var root)
            || undo && change?.ClosureQueueId != parentId
            || proposal.OperationVariant == OrganizationalPlanOperations.CancelReturn && change?.ReturnPreparationQueueId != parentId)
            return [];
        if (root.Id != transition.Id && (root.Status != ExecutionQueueStatuses.Completed
            || root.EntityType != nameof(PersonOrganizationalAssignment) || root.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle))
            return [];
        if (undo)
        {
            if (root.EntityId != target.Id || root.Id != transition.Id && root.OperationType != ExecutionOperationTypes.Delete)
                return [];
        }
        else if (movement is null || !MatchesReturn(transition, movement, at)
            || !(root.Id == movement.PreparationQueueItemId && root.EntityId == movement.SourceAssignmentId
                && root.OperationType == ExecutionOperationTypes.Move
                || root.EntityId == target.Id && root.OperationType == ExecutionOperationTypes.UpdateAttributes
                && ReadProposal(root).OperationVariant is OrganizationalPlanOperations.CompensateMovement
                    or OrganizationalPlanOperations.CancelClosure or OrganizationalPlanOperations.CancelReturn)) return [];

        if (!await db.AccessChangeEntitySnapshots.AsNoTracking().AnyAsync(x => !x.IsDeleted && x.AppliedAt.HasValue
            && !x.RevertedAt.HasValue && x.ExecutionQueueItemId == parentId
            && x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == root.EntityId, ct)) return [];
        var active = known.Values.Where(x => Pending.Contains(x.Status) && DescendsFrom(x, parentId, known)).ToArray();
        var owned = new HashSet<long> { transition.Id, parentId };
        AddOwnPreparations(active.Where(x => Unstarted(x) && x.EntityId == transitionEntity
            && x.EntityType == nameof(PersonOrganizationalAssignment)).ToArray(), [transition.Id], owned);
        return active.Any(x => !owned.Contains(x.Id)) ? [] : owned;
    }

    private static bool Unstarted(ExecutionQueueItem task) => task.Attempts == 0 && !task.StartedAt.HasValue
        && task.Status is ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Queued;

    internal static bool MatchesReturn(ExecutionQueueItem transition, PersonOrganizationalMovement movement, DateTimeOffset at)
    {
        try
        {
            using var json = JsonDocument.Parse(transition.PayloadJson);
            var data = json.RootElement;
            return Unstarted(transition) && transition.EntityId == movement.ReturnAssignmentId
                && transition.OperationType == ExecutionOperationTypes.Move && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("movementId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var value) && value == movement.Id
                && data.TryGetProperty("previousAssignmentId", out var previous) && previous.ValueKind == JsonValueKind.Number
                && previous.TryGetInt64(out var source) && source == movement.TargetAssignmentId
                && data.TryGetProperty("isReturn", out var returning) && returning.ValueKind == JsonValueKind.True
                && data.TryGetProperty("transitionAt", out var date) && date.ValueKind == JsonValueKind.String
                && date.TryGetDateTimeOffset(out var moment) && moment == at;
        }
        catch (JsonException) { return false; }
    }
}
