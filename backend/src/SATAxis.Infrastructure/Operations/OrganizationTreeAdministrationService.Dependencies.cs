using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    private async Task<string> UnitModelDependenciesAsync(OrganizationUnit unit, OrganizationUnitModelDefinition after,
        PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        var pairs = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unit.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.PublicId, x.PositionId, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var pairIds = pairs.Select(x => x.Id).ToArray();
        var selected = after.Positions.Select(x => x.PositionId).ToArray();
        var positionIds = (await _db.Positions.IgnoreQueryFilters().Where(x => selected.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct)).Union(pairs.Select(x => x.PositionId)).Order().ToArray();
        var links = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPositionId)).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.LaborRoleId, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var general = await _db.PositionLaborRoles.AsNoTracking().Where(x => positionIds.Contains(x.PositionId)).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.LaborRoleId, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var selectedRoles = after.Positions.SelectMany(x => x.LaborRoleIds).Distinct().ToArray();
        var roleIds = (await _db.LaborRoles.IgnoreQueryFilters().Where(x => selectedRoles.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct))
            .Union(links.Select(x => x.LaborRoleId)).Union(general.Select(x => x.LaborRoleId)).Order().ToArray();
        var typeId = await _db.OrganizationUnitTypes.IgnoreQueryFilters().Where(x => x.PublicId == after.OrganizationUnitTypeId).Select(x => x.Id).SingleAsync(ct);
        var companyIds = await _db.Companies.IgnoreQueryFilters().Where(x => x.PublicId == after.CompanyId || x.Id == unit.CompanyId).Select(x => x.Id).ToArrayAsync(ct);
        var personIds = (await _db.Persons.IgnoreQueryFilters().Where(x => x.PublicId == after.ResponsiblePersonId).Select(x => x.Id).ToArrayAsync(ct))
            .Union(unit.ResponsiblePersonId.HasValue ? [unit.ResponsiblePersonId.Value] : Array.Empty<long>()).Order().ToArray();
        var tree = new HashSet<long>();
        var parentIds = new List<long>();
        if (unit.ParentOrganizationUnitId.HasValue) parentIds.Add(unit.ParentOrganizationUnitId.Value);
        if (after.ParentId.HasValue) parentIds.Add(await _db.OrganizationUnits.IgnoreQueryFilters().Where(x => x.PublicId == after.ParentId).Select(x => x.Id).SingleAsync(ct));
        foreach (var parent in parentIds)
        {
            long? next = parent; var seen = new HashSet<long>();
            while (next.HasValue)
            {
                if (!seen.Add(next.Value)) throw new InvalidOperationException("La jerarquía conserva un ciclo y no permite aplicar el cambio.");
                tree.Add(next.Value);
                next = await _db.OrganizationUnits.IgnoreQueryFilters().Where(x => x.Id == next.Value).Select(x => x.ParentOrganizationUnitId).SingleAsync(ct);
            }
        }
        var frontier = new[] { unit.Id };
        while (frontier.Length != 0)
        {
            var children = await _db.OrganizationUnits.AsNoTracking().Where(x => x.ParentOrganizationUnitId.HasValue && frontier.Contains(x.ParentOrganizationUnitId.Value)).Select(x => x.Id).ToArrayAsync(ct);
            frontier = children.Where(tree.Add).ToArray();
        }
        tree.Remove(unit.Id);
        var technicalRoleIds = scope.TechnicalRoleIds.Distinct().Order().ToArray();
        var permissionIds = scope.TechnicalPermissionIds.Distinct().Order().ToArray();
        var resourceIds = (await _db.TechnicalRoles.IgnoreQueryFilters().Where(x => technicalRoleIds.Contains(x.Id) && x.TechnicalAccessResourceId.HasValue)
            .Select(x => x.TechnicalAccessResourceId!.Value).ToArrayAsync(ct)).Union(await _db.TechnicalPermissions.IgnoreQueryFilters()
            .Where(x => permissionIds.Contains(x.Id)).Select(x => x.TechnicalAccessResourceId).ToArrayAsync(ct)).Order().ToArray();
        return JsonSerializer.Serialize(new { Pairs = pairs, Links = links, GeneralRoles = general,
            Positions = await UnitReferencesAsync<Position>(positionIds, ct), LaborRoles = await UnitReferencesAsync<LaborRole>(roleIds, ct),
            Types = await UnitReferencesAsync<OrganizationUnitType>([unit.OrganizationUnitTypeId, typeId], ct),
            Companies = await UnitReferencesAsync<Company>(companyIds, ct), Persons = await UnitReferencesAsync<Person>(personIds, ct),
            Tree = await UnitReferencesAsync<OrganizationUnit>(tree.ToArray(), ct),
            TechnicalRoles = await UnitReferencesAsync<TechnicalRole>(technicalRoleIds, ct), Permissions = await UnitReferencesAsync<TechnicalPermission>(permissionIds, ct),
            Resources = await UnitReferencesAsync<TechnicalAccessResource>(resourceIds, ct) }, ModelJson);
    }

    private Task<UnitModelReference[]> UnitReferencesAsync<TEntity>(IReadOnlyCollection<long> ids, CancellationToken ct) where TEntity : PublicEntity
        => _db.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id)
            .Select(x => new UnitModelReference(x.Id, x.PublicId, Convert.ToBase64String(x.RowVersion), x.IsDeleted)).ToArrayAsync(ct);

    private static string RelevantUnitDependencies(string json, Guid? explicitOwner)
    {
        var data = JsonNode.Parse(json)!.AsObject();
        var people = data["persons"]?.Deserialize<UnitModelReference[]>(ModelJson) ?? [];
        data["persons"] = JsonSerializer.SerializeToNode(people.Where(person => person.PublicId == explicitOwner).ToArray(), ModelJson);
        return data.ToJsonString();
    }

    private sealed record UnitModelReference(long Id, Guid PublicId, string RowVersion, bool IsDeleted);
}
