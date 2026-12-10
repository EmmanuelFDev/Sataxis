using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class OrganizationalMovementReconciliationCheckpoint(SataxisDbContext db)
{
    public async Task CaptureAsync(ExecutionQueueItem queue, PrepareEntityAccessChangeTaskRequest request, CancellationToken ct)
    {
        var definition = JsonSerializer.Deserialize<OrganizationalMovementProposal>(request.ModelDefinitionJson!)
            ?? throw new InvalidOperationException("Falta la definición del movimiento.");
        var source = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.Id == request.EntityId && !x.IsDeleted, ct);
        if (PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is { } existing)
        {
            if (existing.EntityType != nameof(PersonOrganizationalAssignment) || existing.EntityId != source.Id
                || !existing.PersonScopes.ContainsKey(source.PersonId))
                throw new InvalidOperationException("El movimiento conserva el alcance de otra solicitud.");
            return;
        }
        var materializer = new PolicyAccessReconciliationScopeMaterializer(db);
        var previous = await materializer.MaterializeAsync(await new PolicyAccessReconciliationScopeService(db)
            .ForOrganizationalAssignmentAsync(source.PersonId, source.Id, ct), ct);
        var pair = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.Id == definition.TargetOrganizationUnitPositionId && !x.IsDeleted, ct);
        var laborIds = await db.PositionLaborRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PositionId == pair.PositionId).Select(x => x.LaborRoleId)
            .Union(db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(x => !x.IsDeleted && x.OrganizationUnitPositionId == pair.Id).Select(x => x.LaborRoleId)).ToArrayAsync(ct);
        var roles = await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && laborIds.Contains(x.LaborRoleId)).Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(ct);
        var permissions = await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && laborIds.Contains(x.LaborRoleId)).Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(ct);
        var next = await materializer.MaterializeAsync(new(roles, [], permissions), ct);
        var grants = next.TechnicalRoleIds.Except(previous.TechnicalRoleIds).ToArray();
        var grantsPermissions = next.TechnicalPermissionIds.Except(previous.TechnicalPermissionIds).ToArray();
        var revokes = previous.TechnicalRoleIds.Except(next.TechnicalRoleIds).ToArray();
        var revokePermissions = previous.TechnicalPermissionIds.Except(next.TechnicalPermissionIds).ToArray();
        var scope = new PolicyAccessReconciliationScope([], grants.Union(revokes).ToArray(),
            grantsPermissions.Union(revokePermissions).ToArray(), GrantTechnicalRoleIds: grants,
            GrantTechnicalPermissionIds: grantsPermissions, RemovedTechnicalRoleIds: revokes, RemovedTechnicalPermissionIds: revokePermissions,
            ReconcileAccountSelection: grants.Length > 0 || grantsPermissions.Length > 0);
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), source.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [source.PersonId] = scope }).Write(queue.ResultJson);
        await TemporalAccessDestinationBinding.CaptureAsync(db, queue, ct);
    }
}
