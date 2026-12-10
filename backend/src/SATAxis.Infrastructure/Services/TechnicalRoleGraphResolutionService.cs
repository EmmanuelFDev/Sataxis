using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Carga únicamente el grafo alcanzable antes de resolver sus destinos físicos.
/// Las fronteras de Aplicación y Conector se aplican a los destinos, no a los contenedores.
/// </summary>
public sealed partial class TechnicalRoleGraphResolutionService(SataxisDbContext db)
{
    public Task<TechnicalRoleResolution> ResolveAsync(
        IEnumerable<long> requestedRoleIds,
        string operationType,
        CancellationToken cancellationToken = default)
        => ResolveCoreAsync(requestedRoleIds, operationType, false, cancellationToken);

    internal Task<TechnicalRoleResolution> ResolveForReportAsync(IEnumerable<long> requestedRoleIds,
        string operationType, CancellationToken cancellationToken)
        => ResolveCoreAsync(requestedRoleIds, operationType, true, cancellationToken);

    private async Task<TechnicalRoleResolution> ResolveCoreAsync(IEnumerable<long> requestedRoleIds,
        string operationType, bool resolutionOnly, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operationType))
            throw new InvalidOperationException("Debe indicar la operación que se desea resolver.");
        var roots = requestedRoleIds.Distinct().Order().ToArray();
        if (roots.Any(id => id <= 0))
            throw new InvalidOperationException("Los Roles Técnicos solicitados deben ser válidos.");

        var isRevoke = string.Equals(operationType.Trim(), TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase);
        bool CanExpand(TechnicalRole role) => !role.IsDeleted && (isRevoke || string.IsNullOrWhiteSpace(role.Status)
            || role.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) || role.Status.Equals("Activo", StringComparison.OrdinalIgnoreCase));
        var graph = await LoadGraphAsync(roots, CanExpand, cancellationToken, resolutionOnly: resolutionOnly);
        var activeRoleIds = graph.Roles.Where(CanExpand).Select(role => role.Id).ToArray();
        var operationsQuery = db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(operation => !operation.IsDeleted && activeRoleIds.Contains(operation.TechnicalRoleId))
            .OrderBy(operation => operation.Id);
        var operations = resolutionOnly
            ? await operationsQuery.Select(x => new TechnicalRoleOperation { Id = x.Id, TechnicalRoleId = x.TechnicalRoleId,
                IsDeleted = x.IsDeleted, Status = x.Status, OperationType = x.OperationType, TargetScope = x.TargetScope,
                ConfigurationSource = x.ConfigurationSource, ExecutionMode = x.ExecutionMode }).ToListAsync(cancellationToken)
            : await operationsQuery.ToListAsync(cancellationToken);

        return new TechnicalRoleExecutionResolver().Resolve(roots, operationType,
            graph.Roles, graph.Permissions, graph.Links, graph.Relations, operations);
    }

    /// <summary>Valida la propuesta y todos sus padres antes de guardar o aplicar el cambio gobernado.</summary>
    public async Task<IReadOnlySet<(long ApplicationId, long ConnectorId)>> ValidateCompositionAsync(TechnicalRole proposedRole, IReadOnlyCollection<long> permissionIds,
        IReadOnlyCollection<TechnicalRoleComposition> proposedRelations, CancellationToken cancellationToken = default)
    {
        var ancestors = new HashSet<long> { proposedRole.Id };
        var pending = ancestors.ToArray();
        while (pending.Length > 0)
        {
            var parents = await db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(relation => pending.Contains(relation.ContributingTechnicalRoleId)
                    && relation.ReceivingTechnicalRole != null && !relation.ReceivingTechnicalRole.IsDeleted)
                .Select(relation => relation.ReceivingTechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
            pending = parents.Where(ancestors.Add).ToArray();
        }
        var graph = await LoadGraphAsync(ancestors, role => !role.IsDeleted, cancellationToken,
            proposedRole, permissionIds, proposedRelations);
        var roles = graph.Roles.Where(role => !role.IsDeleted).ToDictionary(role => role.Id);
        var permissions = graph.Permissions.Where(permission => !permission.IsDeleted).ToDictionary(permission => permission.Id);
        var destinations = TechnicalRoleCompositionScopeValidator.ResolveDestinations(roles, permissions,
            graph.Links.Where(link => roles.ContainsKey(link.TechnicalRoleId) && permissions.ContainsKey(link.TechnicalPermissionId)).ToArray(),
            graph.Relations.Where(relation => roles.ContainsKey(relation.ReceivingTechnicalRoleId) && roles.ContainsKey(relation.ContributingTechnicalRoleId)).ToArray());
        await ValidateReferencedScopesAsync(ancestors, roles, destinations, cancellationToken);
        return destinations[proposedRole.Id];
    }

    public async Task<IReadOnlyDictionary<long, IReadOnlySet<(long ApplicationId, long ConnectorId)>>> ResolveDestinationsAsync(
        IEnumerable<long> requestedRoleIds, CancellationToken cancellationToken = default)
    {
        // Resolver destinos usa claves, estado y ámbito; no necesita nombres,
        // configuración ni los textos de auditoría del grafo alcanzable.
        var graph = await LoadGraphAsync(requestedRoleIds, role => !role.IsDeleted, cancellationToken, resolutionOnly: true);
        var roles = graph.Roles.Where(role => !role.IsDeleted).ToDictionary(role => role.Id);
        var permissions = graph.Permissions.Where(permission => !permission.IsDeleted).ToDictionary(permission => permission.Id);
        return TechnicalRoleCompositionScopeValidator.ResolveDestinations(roles, permissions,
            graph.Links.Where(link => roles.ContainsKey(link.TechnicalRoleId) && permissions.ContainsKey(link.TechnicalPermissionId)).ToArray(),
            graph.Relations.Where(relation => roles.ContainsKey(relation.ReceivingTechnicalRoleId) && roles.ContainsKey(relation.ContributingTechnicalRoleId)).ToArray());
    }

    internal async Task<long[]> FindContributingRootsAsync(IEnumerable<long> candidateRootIds,
        IEnumerable<long> roleIds, IEnumerable<long> permissionIds, CancellationToken cancellationToken)
        => candidateRootIds.Where((await FindAffectedRolesAsync(roleIds, permissionIds, cancellationToken)).Contains)
            .Distinct().Order().ToArray();

    internal async Task<HashSet<long>> FindAffectedRolesAsync(IEnumerable<long> roleIds,
        IEnumerable<long> permissionIds, CancellationToken cancellationToken)
    {
        var permissionSet = permissionIds.Distinct().ToArray();
        var ancestors = roleIds.ToHashSet();
        if (permissionSet.Length > 0)
            ancestors.UnionWith(await db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(link => permissionSet.Contains(link.TechnicalPermissionId))
                .Select(link => link.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken));
        var pending = ancestors.ToArray();
        while (pending.Length > 0)
        {
            var parents = await db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(relation => pending.Contains(relation.ContributingTechnicalRoleId)
                    && relation.ReceivingTechnicalRole != null && !relation.ReceivingTechnicalRole.IsDeleted)
                .Select(relation => relation.ReceivingTechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
            pending = parents.Where(ancestors.Add).ToArray();
        }
        return ancestors;
    }

    internal async Task<TechnicalRoleGraph> LoadGraphAsync(IEnumerable<long> roots, Func<TechnicalRole, bool> canExpand,
        CancellationToken cancellationToken, TechnicalRole? proposedRole = null,
        IReadOnlyCollection<long>? proposedPermissionIds = null, IReadOnlyCollection<TechnicalRoleComposition>? proposedRelations = null,
        bool resolutionOnly = false)
    {
        var roles = new Dictionary<long, TechnicalRole>();
        var relations = new List<TechnicalRoleComposition>();
        var pending = roots.ToHashSet();
        while (pending.Count > 0)
        {
            var batchIds = pending.Order().ToArray();
            var persistedIds = batchIds.Where(id => id != proposedRole?.Id).ToArray();
            var roleQuery = db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(role => persistedIds.Contains(role.Id)).OrderBy(role => role.Id);
            var batch = resolutionOnly
                ? await roleQuery.Select(x => new TechnicalRole { Id = x.Id, Status = x.Status, IsDeleted = x.IsDeleted,
                    MaterializationMode = x.MaterializationMode, DefaultTargetScope = x.DefaultTargetScope,
                    BusinessApplicationId = x.BusinessApplicationId, ConnectorId = x.ConnectorId }).ToListAsync(cancellationToken)
                : await roleQuery.ToListAsync(cancellationToken);
            if (proposedRole is not null && pending.Contains(proposedRole.Id)) batch.Add(proposedRole);
            if (batch.Count != batchIds.Length)
                throw new InvalidOperationException("La composición contiene un Rol Técnico que no pudo resolverse.");
            foreach (var role in batch) roles.Add(role.Id, role);

            var expandableIds = batch.Where(canExpand)
                .Select(role => role.Id).ToArray();
            var persistedExpandableIds = expandableIds.Where(id => id != proposedRole?.Id).ToArray();
            var relationsQuery = db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(relation => persistedExpandableIds.Contains(relation.ReceivingTechnicalRoleId))
                .OrderBy(relation => relation.Id);
            var batchRelations = resolutionOnly
                ? await relationsQuery.Select(x => new TechnicalRoleComposition { Id = x.Id,
                    ReceivingTechnicalRoleId = x.ReceivingTechnicalRoleId, ContributingTechnicalRoleId = x.ContributingTechnicalRoleId })
                    .ToListAsync(cancellationToken)
                : await relationsQuery.ToListAsync(cancellationToken);
            if (proposedRole is not null && expandableIds.Contains(proposedRole.Id)) batchRelations.AddRange(proposedRelations ?? []);
            relations.AddRange(batchRelations);
            pending = batchRelations.Select(relation => relation.ContributingTechnicalRoleId)
                .Where(id => !roles.ContainsKey(id)).ToHashSet();
        }

        var activeRoleIds = roles.Values.Where(canExpand)
            .Select(role => role.Id).ToArray();
        var persistedActiveRoleIds = activeRoleIds.Where(id => id != proposedRole?.Id).ToArray();
        var linksQuery = db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(link => persistedActiveRoleIds.Contains(link.TechnicalRoleId)).OrderBy(link => link.Id);
        var links = resolutionOnly
            ? await linksQuery.Select(x => new TechnicalRolePermission { Id = x.Id, TechnicalRoleId = x.TechnicalRoleId,
                TechnicalPermissionId = x.TechnicalPermissionId }).ToListAsync(cancellationToken)
            : await linksQuery.ToListAsync(cancellationToken);
        if (proposedRole is not null && activeRoleIds.Contains(proposedRole.Id))
            links.AddRange((proposedPermissionIds ?? []).Select(id => new TechnicalRolePermission
                { TechnicalRoleId = proposedRole.Id, TechnicalPermissionId = id }));
        var permissionIds = links.Select(link => link.TechnicalPermissionId).Distinct().ToArray();
        var permissionQuery = db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissionIds.Contains(permission.Id)).OrderBy(permission => permission.Id);
        var permissions = resolutionOnly
            ? await permissionQuery.Select(x => new TechnicalPermission { Id = x.Id, Status = x.Status, IsDeleted = x.IsDeleted,
                BusinessApplicationId = x.BusinessApplicationId, ConnectorId = x.ConnectorId }).ToListAsync(cancellationToken)
            : await permissionQuery.ToListAsync(cancellationToken);
        if (permissions.Count != permissionIds.Length)
            throw new InvalidOperationException("La composición contiene un Permiso Técnico que no pudo resolverse.");
        return new(roles.Values.ToArray(), permissions, links, relations);
    }

}
