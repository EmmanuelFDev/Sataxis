using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Batch;

public sealed partial class AccessImpactPopulationQuery
{
    public async Task<IReadOnlyList<long>> GetForTechnicalPermissionCompositionByInternalIdsAsync(
        long internalTechnicalPermissionId, IReadOnlyCollection<long> internalTechnicalRoleIds,
        CancellationToken cancellationToken = default)
    {
        if (internalTechnicalPermissionId <= 0 || internalTechnicalRoleIds.Any(id => id <= 0))
            throw new InvalidOperationException("El alcance de composición técnica contiene identificadores inválidos.");
        var changedRoles = internalTechnicalRoleIds.ToHashSet();
        if (changedRoles.Count == 0) return [];
        var permission = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalTechnicalPermissionId && !x.IsDeleted)
            .Select(x => new { x.BusinessApplicationId, x.Connector!.TechnicalConnection.TechnicalPlatformId })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("No se pudo resolver el Permiso Técnico de la composición.");
        var roots = new HashSet<long>();
        foreach (var roleId in changedRoles)
            roots.UnionWith(await ResolveAffectedRoleTreeAsync(roleId, cancellationToken));

        // El árbol indica candidatos, no autoridad: sólo cuenta un camino ejecutable
        // que llega al Permiso por uno de los vínculos realmente modificados.
        var resolution = await new PolicyAccessReconciliationScopeMaterializer(_db).ResolveRolesAsync(
            roots, permission.BusinessApplicationId, permission.TechnicalPlatformId,
            TechnicalPermissionOperationTypes.Grant, cancellationToken);
        var contributingRoots = resolution?.Targets
            .Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                && target.TargetId == internalTechnicalPermissionId)
            .SelectMany(target => target.Paths)
            .Where(path => path.Count > 0 && changedRoles.Contains(path[^1].TechnicalRoleId))
            .Select(path => path[0].TechnicalRoleId).ToHashSet() ?? [];
        if (contributingRoots.Count == 0) return [];

        var laborRoleIds = await (
            from requirement in _db.LaborRoleTechnicalRoleRequirements.AsNoTracking()
            join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on requirement.LaborRoleId equals role.Id
            where !requirement.IsDeleted && contributingRoots.Contains(requirement.TechnicalRoleId)
            select role.Id).Distinct().ToArrayAsync(cancellationToken);
        var people = new HashSet<long>();
        foreach (var laborRoleId in laborRoleIds)
            people.UnionWith((await GetForLaborRoleByInternalIdAsync(laborRoleId, cancellationToken))?.PersonIds ?? []);
        foreach (var roleId in contributingRoots)
            people.UnionWith(await ResolvePersonsForAgileRoleAsync(roleId, cancellationToken));
        return people.Order().ToArray();
    }
}
