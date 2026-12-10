using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class FormalAssignmentReconciliationCheckpointService
{
    internal async Task<PolicyAccessReconciliationScope> ForUnitStateChangeAsync(long? personId, long unitId, string payloadJson, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
        using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
        PolicyAccessReconciliationScope physical;
        if (personId.HasValue)
        {
            var logical = await new PolicyAccessReconciliationScopeService(db).ForFormalStateChangeAsync(personId.Value,
                nameof(OrganizationUnit), unitId, ct);
            physical = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(logical, ct);
        }
        else
        {
            var pairs = await (from pair in db.OrganizationUnitPositions.AsNoTracking()
                join position in db.Positions.AsNoTracking() on pair.PositionId equals position.Id
                where pair.OrganizationUnitId == unitId && (position.Status == "" || position.Status == "Active" || position.Status == "Activo")
                select new { pair.Id, pair.PositionId }).ToArrayAsync(ct);
            var pairIds = pairs.Select(x => x.Id).ToArray(); var positionIds = pairs.Select(x => x.PositionId).ToArray();
            var now = DateTimeOffset.UtcNow;
            var general = await db.PositionLaborRoles.AsNoTracking().Where(x => positionIds.Contains(x.PositionId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")).Select(x => x.LaborRoleId).ToArrayAsync(ct);
            var contextual = await db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPositionId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo") && (!x.ValidTo.HasValue || x.ValidTo > now))
                .Select(x => x.LaborRoleId).ToArrayAsync(ct);
            var additional = await (from link in db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                join assignment in db.PersonOrganizationalAssignments.AsNoTracking() on link.PersonOrganizationalAssignmentId equals (long?)assignment.Id
                where pairIds.Contains(assignment.OrganizationUnitPositionId) && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
                    && (!link.ValidTo.HasValue || link.ValidTo > now) select link.LaborRoleId).ToArrayAsync(ct);
            var roleIds = general.Union(contextual).Union(additional).ToArray();
            roleIds = await db.LaborRoles.AsNoTracking().OperationallyEffective().Where(x => roleIds.Contains(x.Id)).Select(x => x.Id).ToArrayAsync(ct);
            physical = await ForChangedRolesAsync([], roleIds, ct);
        }
        return WithDirections(physical, Effective(after.RootElement) ? physical : PolicyAccessReconciliationScope.Empty,
            Effective(before.RootElement) ? physical : PolicyAccessReconciliationScope.Empty);
    }
}
