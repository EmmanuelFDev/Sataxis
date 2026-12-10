using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class FormalAssignmentReconciliationCheckpointService
{
    internal static PolicyAccessReconciliationScope MergePhysicalScopes(IEnumerable<PolicyAccessReconciliationScope> source)
    {
        var scopes = source.ToArray();
        return new([], scopes.SelectMany(x => x.TechnicalRoleIds).Distinct().Order().ToArray(),
            scopes.SelectMany(x => x.TechnicalPermissionIds).Distinct().Order().ToArray(),
            RemovedTechnicalRoleIds: scopes.SelectMany(x => x.RemovedTechnicalRoleIds ?? []).Distinct().Order().ToArray(),
            RemovedTechnicalPermissionIds: scopes.SelectMany(x => x.RemovedTechnicalPermissionIds ?? []).Distinct().Order().ToArray(),
            GrantTechnicalRoleIds: scopes.SelectMany(x => x.GrantTechnicalRoleIds ?? []).Distinct().Order().ToArray(),
            GrantTechnicalPermissionIds: scopes.SelectMany(x => x.GrantTechnicalPermissionIds ?? []).Distinct().Order().ToArray());
    }

    internal async Task<PolicyAccessReconciliationScope> ForContextualModelChangeAsync(long? personId, long pairId, string payloadJson, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
        using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
        var oldIds = PublicRoles(before.RootElement); var newIds = PublicRoles(after.RootElement); var allIds = oldIds.Union(newIds).ToArray();
        var pair = await (from relation in db.OrganizationUnitPositions.AsNoTracking()
            join unit in db.OrganizationUnits.AsNoTracking() on relation.OrganizationUnitId equals unit.Id
            join position in db.Positions.AsNoTracking() on relation.PositionId equals position.Id
            where relation.Id == pairId select new { UnitStatus = unit.Status, PositionStatus = position.Status }).SingleAsync(ct);
        if (pair.UnitStatus is not ("" or "Active" or "Activo") || pair.PositionStatus is not ("" or "Active" or "Activo"))
            return PolicyAccessReconciliationScope.Empty;
        var links = await db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => x.OrganizationUnitPositionId == pairId)
            .Select(x => new { x.LaborRoleId, x.Status, x.ValidFrom, x.ValidTo }).ToArrayAsync(ct);
        var roles = await db.LaborRoles.AsNoTracking().OperationallyEffective().Where(x => allIds.Contains(x.PublicId))
            .Select(x => new { x.Id, x.PublicId }).ToArrayAsync(ct); var now = DateTimeOffset.UtcNow;
        long[] EffectiveRoles(Guid[] selected, bool proposed)
        {
            var effective = new List<long>();
            foreach (var role in roles.Where(x => selected.Contains(x.PublicId)))
            {
                var link = links.SingleOrDefault(x => x.LaborRoleId == role.Id);
                if (link is null) { if (proposed) effective.Add(role.Id); continue; }
                if ((link.Status is "" or "Active" or "Activo") && (!link.ValidTo.HasValue || link.ValidTo > now)
                    && (!personId.HasValue || !link.ValidFrom.HasValue || link.ValidFrom <= now)) effective.Add(role.Id);
            }
            return effective.ToArray();
        }
        return await ForChangedRolesAsync(EffectiveRoles(oldIds, false), EffectiveRoles(newIds, true), ct);
    }

    internal async Task<PolicyAccessReconciliationScope> ForPositionRoleChangeAsync(long? personId, string payloadJson, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
        using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
        var positions = personId.HasValue
            ? await (from assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(db, DateTimeOffset.UtcNow)
                join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
                where assignment.PersonId == personId.Value && !pair.IsDeleted
                select pair.PositionId).Distinct().ToArrayAsync(ct)
            : FormalRoleLinkChangeScope.ReadPositionIds(before.RootElement.GetRawText(), after.RootElement.GetRawText()).ToArray();
        return await ForChangedRolesAsync(InternalRole(before.RootElement, positions), InternalRole(after.RootElement, positions), ct);
    }
}
