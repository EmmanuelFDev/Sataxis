using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    internal async Task<Dictionary<long, PolicyAccessReconciliationScope>> CurrentModelScopesAsync(string payloadJson, CancellationToken ct)
    {
        var (unitId, before, after) = ReadModelProposal(payloadJson);
        return await UnitModelScopesAsync(unitId, before, after, ct);
    }

    internal Task<PolicyAccessReconciliationScope> CurrentModelPopulationScopeAsync(string payloadJson, CancellationToken ct)
    {
        var (unitId, before, after) = ReadModelProposal(payloadJson);
        return UnitPotentialScopeAsync(unitId, before, after, ct);
    }

    private static (long UnitId, OrganizationUnitModelDefinition? Before, OrganizationUnitModelDefinition After) ReadModelProposal(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        var beforeJson = payload.RootElement.GetProperty("beforeJson").GetString()!;
        var afterJson = payload.RootElement.GetProperty("afterJson").GetString()!;
        return (payload.RootElement.GetProperty("entityId").GetInt64(), beforeJson == "{}" ? null
            : JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(beforeJson, ModelJson),
            JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(afterJson, ModelJson)
                ?? throw new InvalidOperationException("La propuesta no conserva la definición completa de la Unidad."));
    }

    private async Task<PolicyAccessReconciliationScope> UnitPotentialScopeAsync(long unitId,
        OrganizationUnitModelDefinition? before, OrganizationUnitModelDefinition after, CancellationToken ct)
    {
        if (before is null) return PolicyAccessReconciliationScope.Empty;
        var selectedPositions = before.Positions.Select(x => x.PositionId).Union(after.Positions.Select(x => x.PositionId)).ToArray();
        var positions = await _db.Positions.AsNoTracking()
            .Where(x => selectedPositions.Contains(x.PublicId) && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => new { x.Id, x.PublicId }).ToArrayAsync(ct);
        var ids = positions.Select(x => x.Id).ToArray();
        var pairs = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unitId && ids.Contains(x.PositionId))
            .Select(x => new { x.Id, x.PositionId }).ToArrayAsync(ct);
        var pairIds = pairs.Select(x => x.Id).ToArray();
        var general = await _db.PositionLaborRoles.AsNoTracking().Where(x => ids.Contains(x.PositionId)
            && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")).Select(x => new { x.PositionId, x.LaborRoleId }).ToArrayAsync(ct);
        var contextual = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPositionId))
            .Select(x => new { PairId = x.OrganizationUnitPositionId, x.LaborRoleId, x.Status, x.ValidTo }).ToArrayAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var additional = await (from link in _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            join assignment in _db.PersonOrganizationalAssignments.AsNoTracking() on link.PersonOrganizationalAssignmentId equals (long?)assignment.Id
            where pairIds.Contains(assignment.OrganizationUnitPositionId) && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
                && (!link.ValidTo.HasValue || link.ValidTo > now)
            select new { PairId = assignment.OrganizationUnitPositionId, link.LaborRoleId }).ToArrayAsync(ct);
        var roles = await _db.LaborRoles.AsNoTracking().OperationallyEffective().Select(x => new { x.Id, x.PublicId }).ToArrayAsync(ct);
        var activeIds = roles.Select(x => x.Id).ToHashSet();
        var scopes = new List<PolicyAccessReconciliationScope>();
        foreach (var position in positions)
        {
            var pairId = pairs.SingleOrDefault(x => x.PositionId == position.Id)?.Id;
            long[] Roles(OrganizationUnitModelDefinition definition)
            {
                var selection = definition.Positions.SingleOrDefault(x => x.PositionId == position.PublicId);
                if (definition.Status != "Active" || selection is null) return [];
                var result = general.Where(x => x.PositionId == position.Id).Select(x => x.LaborRoleId).ToHashSet();
                result.UnionWith(additional.Where(x => x.PairId == pairId).Select(x => x.LaborRoleId));
                foreach (var role in roles.Where(x => selection.LaborRoleIds.Contains(x.PublicId)))
                {
                    var link = contextual.SingleOrDefault(x => x.PairId == pairId && x.LaborRoleId == role.Id);
                    // Una fecha futura ya definida puede entrar en vigencia antes de aplicar el comando.
                    if (link is null || (link.Status is "" or "Active" or "Activo") && (!link.ValidTo.HasValue || link.ValidTo > now)) result.Add(role.Id);
                }
                return result.Where(activeIds.Contains).Order().ToArray();
            }
            scopes.Add(await new FormalAssignmentReconciliationCheckpointService(_db).ForChangedRolesAsync(Roles(before), Roles(after), ct));
        }
        return FormalAssignmentReconciliationCheckpointService.MergePhysicalScopes(scopes);
    }
}
