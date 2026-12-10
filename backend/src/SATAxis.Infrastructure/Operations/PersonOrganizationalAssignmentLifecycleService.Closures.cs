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
    // Todos los llamadores conservan la transacción serializable y el bloqueo de la Persona.
    private async Task<OrganizationalClosureMovementPlan?> ReadClosureMovementPlanAsync(
        PersonOrganizationalAssignment assignment, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var movement = await _db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x =>
            x.TargetAssignmentId == assignment.Id && !x.CancelledAt.HasValue
            && x.ReturnAssignment != null && !x.ReturnAssignment.IsDeleted && x.ReturnAssignment.ValidFrom > now, ct);
        if (movement is null) return null;
        var returning = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .SingleAsync(x => x.Id == movement.ReturnAssignmentId, ct);
        return new(movement.Id, Convert.ToBase64String(movement.RowVersion), returning.Id,
            Convert.ToBase64String(returning.RowVersion));
    }

    private async Task<OrganizationalClosureMovementPlan?> ReadPersistedClosureMovementPlanAsync(long queueId, CancellationToken ct)
    {
        var payload = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == queueId)
            .Select(x => x.PayloadJson).SingleAsync(ct);
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("modelDefinitionJson", out var definition)
            && definition.ValueKind == JsonValueKind.String
            ? JsonSerializer.Deserialize<OrganizationalClosureMovementPlan>(definition.GetString()!) : null;
    }

    private async Task CancelReturnForClosureAsync(PersonOrganizationalAssignment assignment,
        OrganizationalClosureMovementPlan plan, string reason, CancellationToken ct)
    {
        var movement = await _db.PersonOrganizationalMovements.SingleAsync(x => x.Id == plan.MovementId, ct);
        var returning = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == plan.ReturnAssignmentId, ct);
        await _db.Entry(movement).ReloadAsync(ct);
        await _db.Entry(returning).ReloadAsync(ct);
        var now = _clock.GetUtcNow();
        UpdateVersion.RequireMatch(plan.MovementRowVersion, movement.RowVersion);
        UpdateVersion.RequireMatch(plan.ReturnAssignmentRowVersion, returning.RowVersion);
        if (movement.CancelledAt.HasValue || movement.TargetAssignmentId != assignment.Id
            || movement.PersonId != assignment.PersonId || movement.ReturnAssignmentId != returning.Id
            || returning.PersonId != assignment.PersonId || returning.ValidFrom <= now
            || assignment.ValidFrom > now || assignment.ValidTo != returning.ValidFrom)
            throw new InvalidOperationException("El retorno cambió o ya comenzó. Revise la finalización desde Identidad.");
        if (await _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted && x.PersonOrganizationalAssignmentId == returning.Id, ct))
            throw new InvalidOperationException("El retorno tiene Roles Laborales adicionales vinculados. Deben darse de baja antes de finalizar.");
        // No cancelar la ida ya ejecutada ni transiciones ajenas. El helper rechaza reservas Running.
        await CancelPlanTransitionsAsync([returning.Id], null, ct, entirePeriod: true);
        var before = Snapshot(returning);
        returning.IsDeleted = true;
        returning.DeletedAt = now;
        movement.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        await WriteAuditAsync("CancelReturnForClosure", returning, before,
            new { snapshot = Snapshot(returning), movementId = movement.PublicId, reason },
            "Se canceló el retorno futuro al finalizar la Posición de destino.", ct);
    }

    private static void PreserveClosureMovementPlan(ExecutionQueueItem queue, OrganizationalClosureMovementPlan? plan)
    {
        if (plan is null) return;
        var payload = JsonNode.Parse(queue.PayloadJson)!.AsObject();
        payload["modelDefinitionJson"] = JsonSerializer.Serialize(plan);
        queue.PayloadJson = payload.ToJsonString();
    }

    private async Task<OrganizationalClosureMovementPlan?> ReadClosureReturnRestorationAsync(long closureQueueId, CancellationToken ct)
    {
        var closed = await ReadPersistedClosureMovementPlanAsync(closureQueueId, ct);
        if (closed is null) return null;
        var movement = await _db.PersonOrganizationalMovements.AsNoTracking().SingleAsync(x => x.Id == closed.MovementId, ct);
        var returning = await _db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.Id == closed.ReturnAssignmentId, ct);
        if (movement.CancelledAt.HasValue || movement.ReturnAssignmentId != returning.Id || !returning.IsDeleted
            || returning.ValidFrom <= _clock.GetUtcNow())
            throw new InvalidOperationException("El retorno original cambió o su fecha ya pasó; no puede recuperarse cancelando esta finalización.");
        return new(movement.Id, Convert.ToBase64String(movement.RowVersion), returning.Id,
            Convert.ToBase64String(returning.RowVersion));
    }

    private async Task RestoreReturnAfterClosureCancellationAsync(PersonOrganizationalAssignment target,
        OrganizationalClosureMovementPlan plan, string reason, long authorizingTaskId, CancellationToken ct)
    {
        var movement = await _db.PersonOrganizationalMovements.SingleAsync(x => x.Id == plan.MovementId, ct);
        var previous = await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == plan.ReturnAssignmentId, ct);
        await _db.Entry(movement).ReloadAsync(ct);
        await _db.Entry(previous).ReloadAsync(ct);
        UpdateVersion.RequireMatch(plan.MovementRowVersion, movement.RowVersion);
        UpdateVersion.RequireMatch(plan.ReturnAssignmentRowVersion, previous.RowVersion);
        if (movement.TargetAssignmentId != target.Id || movement.PersonId != target.PersonId
            || previous.PersonId != target.PersonId || !previous.IsPrimary || target.ValidTo != previous.ValidFrom)
            throw new InvalidOperationException("La finalización no conserva el retorno original de esta Posición.");
        if (await HasBlockingOverlapAsync(previous.PersonId, previous.OrganizationUnitPositionId, true,
                previous.ValidFrom, previous.ValidTo, target.Id, ct))
            throw new InvalidOperationException("Otra asignación ocupa el período del retorno que se intenta recuperar.");
        // Se cancela una programación pendiente: conservar la fila retirada y crear otra continuación.
        var returning = new PersonOrganizationalAssignment
        {
            PersonId = previous.PersonId, OrganizationUnitPositionId = previous.OrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = previous.ValidFrom, ValidTo = previous.ValidTo,
            AssignmentSource = previous.AssignmentSource, SourceMatrixVersionId = previous.SourceMatrixVersionId,
            ClosureReason = previous.ClosureReason, ContinuationOfAssignmentId = previous.ContinuationOfAssignmentId
        };
        _db.PersonOrganizationalAssignments.Add(returning);
        await _db.SaveChangesAsync(ct);
        movement.ReturnAssignmentId = returning.Id;
        movement.UpdatedAt = _clock.GetUtcNow();
        var decisions = await ReadScheduledReturnAccountDecisionsAsync(movement, previous, ct);
        await EnqueueMovementTransitionAsync(movement, target.Id, returning, true, ct,
            authorizingTaskId: authorizingTaskId, accountDecisions: decisions);
        await WriteAuditAsync("RecoverScheduledReturn", returning, Snapshot(previous),
            new { snapshot = Snapshot(returning), movementId = movement.PublicId, reason },
            "Se recuperó el retorno futuro al cancelar la finalización programada.", ct);
    }
}
