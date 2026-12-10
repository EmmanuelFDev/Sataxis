using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    private async Task<Dictionary<long, PolicyAccessReconciliationScope>> UnitModelScopesAsync(long unitId,
        OrganizationUnitModelDefinition? before, OrganizationUnitModelDefinition after, CancellationToken ct)
    {
        var result = new Dictionary<long, PolicyAccessReconciliationScope>();
        if (before is null || before.Status == after.Status && before.Positions.Count == after.Positions.Count
            && before.Positions.All(x => after.Positions.Any(y => y.PositionId == x.PositionId && y.LaborRoleIds.SequenceEqual(x.LaborRoleIds)))) return result;
        var now = DateTimeOffset.UtcNow;
        var assignments = await (from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, now)
            join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
            join person in _db.Persons.AsNoTracking() on assignment.PersonId equals person.Id
            where pair.OrganizationUnitId == unitId && (position.Status == "" || position.Status == "Active" || position.Status == "Activo")
            orderby assignment.PersonId, assignment.Id
            select new { assignment.Id, assignment.PersonId, pair.PositionId, PositionPublicId = position.PublicId, PairId = pair.Id, person.EmploymentStatus }).ToArrayAsync(ct);
        var pairIds = assignments.Select(x => x.PairId).Distinct().ToArray();
        var positionIds = assignments.Select(x => x.PositionId).Distinct().ToArray();
        var general = await _db.PositionLaborRoles.AsNoTracking().Where(x => positionIds.Contains(x.PositionId)
            && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")).Select(x => new { x.PositionId, x.LaborRoleId }).ToArrayAsync(ct);
        var contextual = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPositionId))
            .Select(x => new { PairId = x.OrganizationUnitPositionId, x.LaborRoleId, x.Status, x.ValidFrom, x.ValidTo }).ToArrayAsync(ct);
        var publicRoles = await _db.LaborRoles.IgnoreQueryFilters().AsNoTracking().Select(x => new { x.Id, x.PublicId }).ToArrayAsync(ct);
        var activeRoles = (await _db.LaborRoles.AsNoTracking().OperationallyEffective().Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
        foreach (var group in assignments.GroupBy(x => x.PersonId).OrderBy(x => x.Key))
        {
            if (!EffectiveAccessCalculationService.IsActive(group.First().EmploymentStatus)) continue;
            var continuationIds = (await OrganizationalAssignmentContinuations.ResolveAsync(_db, group.Key, group.Select(x => x.Id).ToArray(), ct)).Keys.ToArray();
            var additional = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().Where(x => x.PersonId == group.Key && x.PersonOrganizationalAssignmentId.HasValue
                && continuationIds.Contains(x.PersonOrganizationalAssignmentId.Value) && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now)).Select(x => x.LaborRoleId).ToArrayAsync(ct);
            long[] Roles(OrganizationUnitModelDefinition definition)
            {
                if (definition.Status != "Active") return [];
                var selectedPositions = definition.Positions.Where(x => group.Any(a => a.PositionPublicId == x.PositionId)).ToArray();
                var ids = new HashSet<long>(additional);
                ids.UnionWith(general.Where(x => group.Any(a => a.PositionId == x.PositionId)).Select(x => x.LaborRoleId));
                foreach (var selected in selectedPositions)
                {
                    var pairId = group.First(x => x.PositionPublicId == selected.PositionId).PairId;
                    foreach (var role in publicRoles.Where(x => selected.LaborRoleIds.Contains(x.PublicId)))
                    {
                        var link = contextual.SingleOrDefault(x => x.PairId == pairId && x.LaborRoleId == role.Id);
                        if (link is null || (link.Status is "" or "Active" or "Activo") && (!link.ValidFrom.HasValue || link.ValidFrom <= now)
                            && (!link.ValidTo.HasValue || link.ValidTo > now)) ids.Add(role.Id);
                    }
                }
                return ids.Where(activeRoles.Contains).Order().ToArray();
            }
            var scope = await new FormalAssignmentReconciliationCheckpointService(_db).ForChangedRolesAsync(Roles(before), Roles(after), ct);
            if (scope.TechnicalRoleIds.Count != 0 || scope.TechnicalPermissionIds.Count != 0) result[group.Key] = scope;
        }
        return result;
    }
}
