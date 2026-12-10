using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
{
    // El llamador conserva el bloqueo de la Persona y la transacción serializable.
    private async Task<UseCaseResponse> PrepareReturnCancellationAsync(PersonOrganizationalMovement movement,
        PersonOrganizationalAssignment target, CancelOrganizationalPlanRequest request, CancellationToken ct)
    {
        if (request.EffectiveAt.HasValue)
            return UseCaseResponse.BadRequest("Cancele la vuelta programada antes de elegir una nueva fecha.");
        var returning = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == movement.ReturnAssignmentId, ct);
        if (returning is null || returning.ValidFrom <= _clock.GetUtcNow() || target.ValidTo != returning.ValidFrom)
            return UseCaseResponse.Conflict("La vuelta ya ocurrió o cambió y no puede cancelarse.");
        var preparation = await (from snapshot in _db.AccessChangeEntitySnapshots
            join queue in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters() on snapshot.ExecutionQueueItemId equals queue.Id
            where snapshot.EntityType == nameof(PersonOrganizationalAssignment) && snapshot.EntityId == target.Id
                && snapshot.AppliedAt.HasValue && !snapshot.RevertedAt.HasValue
                && queue.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                && queue.OperationType == ExecutionOperationTypes.UpdateAttributes
            orderby snapshot.Id descending
            select new { snapshot, queue.PayloadJson }).FirstOrDefaultAsync(ct);
        if (preparation is null)
            return UseCaseResponse.Conflict("No se conserva la propuesta aplicada de esta vuelta.");
        using var payload = JsonDocument.Parse(preparation.PayloadJson);
        if (payload.RootElement.GetProperty("operationVariant").GetString() != OrganizationalPlanOperations.CompensateMovement)
            return UseCaseResponse.Conflict("La última operación aplicada no corresponde a esta vuelta.");
        var original = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(
            payload.RootElement.GetProperty("modelDefinitionJson").GetString()!)!;
        var approved = JsonNode.Parse(preparation.snapshot.AfterJson)!.AsObject();
        if (original.MovementId != movement.Id || approved["ValidTo"]?.GetValue<DateTimeOffset>() != returning.ValidFrom)
            return UseCaseResponse.Conflict("La propuesta no corresponde a la vuelta programada.");
        var before = JsonNode.Parse(preparation.snapshot.BeforeJson)!.AsObject();
        var after = JsonSerializer.SerializeToNode(Snapshot(target))!.AsObject();
        after["ValidTo"] = before["ValidTo"]?.DeepClone();
        after["ClosureReason"] = before["ClosureReason"]?.DeepClone();
        return await PreparePlanCancellationAsync(target, after, OrganizationalPlanOperations.CancelReturn,
            new(movement.Id, request.RowVersion, null, request.Reason,
                OriginalReturnAssignmentId: original.OriginalReturnAssignmentId,
                ReturnPreparationQueueId: preparation.snapshot.ExecutionQueueItemId), ct);
    }

    private async Task<UseCaseResponse?> ApplyReturnCancellationAsync(PersonOrganizationalAssignment target,
        OrganizationalPlanCancellation definition, string afterJson, long authorizingTaskId, CancellationToken ct)
    {
        var movement = await _db.PersonOrganizationalMovements.SingleAsync(x => x.Id == definition.MovementId, ct);
        UpdateVersion.RequireMatch(definition.MovementRowVersion, movement.RowVersion);
        var returning = await _db.PersonOrganizationalAssignments.SingleOrDefaultAsync(x => x.Id == movement.ReturnAssignmentId, ct);
        var now = _clock.GetUtcNow();
        if (movement.PersonId != target.PersonId || movement.TargetAssignmentId != target.Id || movement.CancelledAt.HasValue
            || !movement.CompensatedAt.HasValue || returning is null || returning.ValidFrom <= now
            || target.ValidTo != returning.ValidFrom || !target.IsPrimary || !returning.IsPrimary)
            return UseCaseResponse.Conflict("La vuelta ya ocurrió o cambió durante la aprobación y no puede cancelarse.");
        var preparation = await _db.AccessChangeEntitySnapshots.SingleAsync(x =>
            x.ExecutionQueueItemId == definition.ReturnPreparationQueueId && x.EntityId == target.Id
            && x.AppliedAt.HasValue && !x.RevertedAt.HasValue, ct);
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == definition.ReturnPreparationQueueId, ct);
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        var original = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(
            payload.RootElement.GetProperty("modelDefinitionJson").GetString()!)!;
        if (payload.RootElement.GetProperty("operationVariant").GetString() != OrganizationalPlanOperations.CompensateMovement
            || original.MovementId != movement.Id || original.OriginalReturnAssignmentId != definition.OriginalReturnAssignmentId
            || JsonNode.Parse(preparation.AfterJson)!["ValidTo"]?.GetValue<DateTimeOffset>() != returning.ValidFrom)
            return UseCaseResponse.Conflict("La propuesta original de la vuelta cambió.");
        var before = JsonNode.Parse(preparation.BeforeJson)!.AsObject();
        var expected = JsonSerializer.SerializeToNode(Snapshot(target))!.AsObject();
        expected["ValidTo"] = before["ValidTo"]?.DeepClone();
        expected["ClosureReason"] = before["ClosureReason"]?.DeepClone();
        GovernedModelUpdateIntent.RequireSameJson(afterJson, expected.ToJsonString());
        var restoredTo = before["ValidTo"]?.GetValue<DateTimeOffset>();
        var previousReturn = definition.OriginalReturnAssignmentId.HasValue
            ? await _db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                .SingleAsync(x => x.Id == definition.OriginalReturnAssignmentId, ct) : null;
        if (movement.RequestedReturnAt.HasValue != (previousReturn is not null)
            || previousReturn is not null && (!previousReturn.IsDeleted || !previousReturn.IsPrimary
                || previousReturn.PersonId != movement.PersonId || previousReturn.ValidFrom != movement.RequestedReturnAt
                || previousReturn.ValidFrom != restoredTo || previousReturn.ValidTo != movement.OriginalValidTo
                || previousReturn.ContinuationOfAssignmentId != movement.SourceAssignmentId
                || previousReturn.OrganizationUnitPositionId != returning.OrganizationUnitPositionId))
            return UseCaseResponse.Conflict("No se conserva íntegro el retorno temporal original.");
        var upper = previousReturn is null ? restoredTo ?? DateTimeOffset.MaxValue
            : previousReturn.ValidTo ?? DateTimeOffset.MaxValue;
        var previousReturnPairId = previousReturn?.OrganizationUnitPositionId ?? 0;
        if (await _db.PersonOrganizationalAssignments.AnyAsync(x => x.PersonId == target.PersonId
            && x.Id != target.Id && x.Id != returning.Id && x.ValidFrom < upper
            && (!x.ValidTo.HasValue || x.ValidTo > returning.ValidFrom)
            && (x.IsPrimary || x.OrganizationUnitPositionId == target.OrganizationUnitPositionId
                || x.OrganizationUnitPositionId == previousReturnPairId), ct))
            return UseCaseResponse.Conflict("Otra asignación ocupa el período que se intenta conservar.");
        // Ese período se elimina por completo, incluidas las transiciones de la vuelta manual.
        await CancelPlanTransitionsAsync([returning.Id], null, ct, entirePeriod: true);
        returning.IsDeleted = true;
        returning.DeletedAt = now;
        // Liberar la primaria futura antes de reabrir el destino o crear la continuación original.
        await _db.SaveChangesAsync(ct);
        target.ValidTo = restoredTo;
        target.ClosureReason = before["ClosureReason"]?.GetValue<string>();
        movement.CompensatedAt = null;
        movement.ReturnAssignmentId = null;
        movement.Reason = definition.Reason;
        await _db.SaveChangesAsync(ct);
        if (previousReturn is not null)
        {
            var continuation = new PersonOrganizationalAssignment
            {
                PersonId = previousReturn.PersonId, OrganizationUnitPositionId = previousReturn.OrganizationUnitPositionId,
                IsPrimary = true, ValidFrom = previousReturn.ValidFrom, ValidTo = previousReturn.ValidTo,
                AssignmentSource = previousReturn.AssignmentSource, SourceMatrixVersionId = previousReturn.SourceMatrixVersionId,
                ContinuationOfAssignmentId = previousReturn.ContinuationOfAssignmentId
            };
            _db.PersonOrganizationalAssignments.Add(continuation);
            await _db.SaveChangesAsync(ct);
            movement.ReturnAssignmentId = continuation.Id;
            var decisions = await ReadScheduledReturnAccountDecisionsAsync(movement, previousReturn, ct);
            await EnqueueMovementTransitionAsync(movement, target.Id, continuation, true, ct,
                authorizingTaskId: authorizingTaskId, accountDecisions: decisions);
        }
        return null;
    }
}
