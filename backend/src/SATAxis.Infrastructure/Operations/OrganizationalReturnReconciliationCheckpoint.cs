using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>La vuelta manual conserva su propia intención, sin reutilizar la aprobación del movimiento de ida.</summary>
internal sealed class OrganizationalReturnReconciliationCheckpoint(SataxisDbContext db)
{
    public async Task CaptureAsync(ExecutionQueueItem queue, PrepareEntityAccessChangeTaskRequest request, CancellationToken ct)
    {
        var definition = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(request.ModelDefinitionJson!)
            ?? throw new InvalidOperationException("La vuelta no conserva su definición.");
        var restoringClosure = request.OperationVariant == OrganizationalPlanOperations.CancelClosure;
        if (restoringClosure && definition.ClosureMovementPlan is null) return;
        var movementId = definition.MovementId ?? definition.ClosureMovementPlan?.MovementId;
        var movement = await db.PersonOrganizationalMovements.AsNoTracking().SingleAsync(x => x.Id == movementId, ct);
        var cancelling = request.OperationVariant == OrganizationalPlanOperations.CancelReturn;
        if (movement.TargetAssignmentId != request.EntityId || movement.CancelledAt.HasValue
            || !restoringClosure && movement.CompensatedAt.HasValue != cancelling)
            throw new InvalidOperationException("La solicitud de vuelta no corresponde al período actual del movimiento.");
        if (PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is { } existing)
        {
            if (existing.EntityType != nameof(PersonOrganizationalAssignment) || existing.EntityId != request.EntityId
                || !existing.PersonScopes.ContainsKey(movement.PersonId))
                throw new InvalidOperationException("La vuelta conserva el alcance de otra solicitud.");
            return;
        }
        if (cancelling && definition.OriginalReturnAssignmentId is null) return;
        var logical = new PolicyAccessReconciliationScopeService(db);
        var materializer = new PolicyAccessReconciliationScopeMaterializer(db);
        var before = await materializer.MaterializeAsync(await logical.ForOrganizationalAssignmentAsync(movement.PersonId, movement.TargetAssignmentId, ct), ct);
        var after = await materializer.MaterializeAsync(await logical.ForOrganizationalAssignmentAsync(movement.PersonId, movement.SourceAssignmentId, ct), ct);
        var grantRoles = after.TechnicalRoleIds.Except(before.TechnicalRoleIds).ToArray();
        var grantPermissions = after.TechnicalPermissionIds.Except(before.TechnicalPermissionIds).ToArray();
        var revokeRoles = before.TechnicalRoleIds.Except(after.TechnicalRoleIds).ToArray();
        var revokePermissions = before.TechnicalPermissionIds.Except(after.TechnicalPermissionIds).ToArray();
        var scope = new PolicyAccessReconciliationScope([], grantRoles.Union(revokeRoles).ToArray(), grantPermissions.Union(revokePermissions).ToArray(),
            GrantTechnicalRoleIds: grantRoles, GrantTechnicalPermissionIds: grantPermissions,
            RemovedTechnicalRoleIds: revokeRoles, RemovedTechnicalPermissionIds: revokePermissions,
            ReconcileAccountSelection: grantRoles.Length > 0 || grantPermissions.Length > 0);
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), request.EntityId,
            new Dictionary<long, PolicyAccessReconciliationScope> { [movement.PersonId] = scope }).Write(queue.ResultJson);
        await TemporalAccessDestinationBinding.CaptureAsync(db, queue, ct);
    }
}
