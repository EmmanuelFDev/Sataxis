using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class FormalAssignmentReconciliationCheckpointService
{
    internal async Task<PolicyAccessReconciliationScope> ForPositionReconciliationAsync(long? personId, long positionId, CancellationToken ct)
    {
        PolicyAccessReconciliationScope physical;
        if (personId.HasValue)
        {
            var logical = await new PolicyAccessReconciliationScopeService(db).ForPositionAsync(personId.Value, positionId, ct);
            physical = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(logical, ct);
        }
        else
        {
            var pairIds = await db.OrganizationUnitPositions.AsNoTracking().Where(x => x.PositionId == positionId).Select(x => x.Id).ToArrayAsync(ct);
            var roles = await db.PositionLaborRoles.AsNoTracking().Where(x => x.PositionId == positionId).Select(x => x.LaborRoleId).ToArrayAsync(ct);
            var contextual = await db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPositionId))
                .Select(x => x.LaborRoleId).ToArrayAsync(ct);
            var additional = await (from link in db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                join assignment in db.PersonOrganizationalAssignments.AsNoTracking() on link.PersonOrganizationalAssignmentId equals (long?)assignment.Id
                where pairIds.Contains(assignment.OrganizationUnitPositionId) select link.LaborRoleId).ToArrayAsync(ct);
            physical = await ForChangedRolesAsync([], roles.Union(contextual).Union(additional).ToArray(), ct);
        }
        // La intención explícita es reconciliar esta fuente completa, en ambos sentidos, sin alcanzar otras fuentes de la Persona.
        return physical with { ReconcileRemovedTargets = false, GrantTechnicalRoleIds = physical.TechnicalRoleIds,
            GrantTechnicalPermissionIds = physical.TechnicalPermissionIds, RemovedTechnicalRoleIds = physical.TechnicalRoleIds,
            RemovedTechnicalPermissionIds = physical.TechnicalPermissionIds };
    }
}
