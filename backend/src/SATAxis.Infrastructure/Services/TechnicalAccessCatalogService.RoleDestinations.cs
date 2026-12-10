using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessCatalogService
{
    internal async Task<IReadOnlyDictionary<long, IReadOnlyList<TechnicalAccessDestination>>> ReadRoleDestinationsAsync(
        IReadOnlyCollection<long> roleIds, CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0) return new Dictionary<long, IReadOnlyList<TechnicalAccessDestination>>();
        var destinations = await new TechnicalRoleGraphResolutionService(_db).ResolveDestinationsAsync(roleIds, cancellationToken);
        var scopes = destinations.Values.SelectMany(value => value).ToHashSet();
        var byScope = await ReadScopeDestinationsAsync(scopes, cancellationToken);
        return roleIds.ToDictionary(id => id, id => (IReadOnlyList<TechnicalAccessDestination>)destinations[id]
            .Select(scope => byScope[scope]).OrderBy(value => value.ApplicationName, StringComparer.Ordinal)
            .ThenBy(value => value.ConnectorName, StringComparer.Ordinal).ThenBy(value => value.ConnectorId).ToArray());
    }

    internal async Task<IReadOnlyDictionary<(long ApplicationId, long ConnectorId), TechnicalAccessDestination>> ReadScopeDestinationsAsync(
        IReadOnlySet<(long ApplicationId, long ConnectorId)> scopes, CancellationToken cancellationToken)
    {
        var applicationIds = scopes.Select(value => value.ApplicationId).Distinct().ToArray();
        var connectorIds = scopes.Select(value => value.ConnectorId).Distinct().ToArray();
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(application => applicationIds.Contains(application.Id))
            .Select(application => new { application.Id, application.PublicId, application.Name })
            .ToDictionaryAsync(application => application.Id, cancellationToken);
        var connectors = await (from connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                on connector.TechnicalConnection.TechnicalPlatformId equals platform.Id
            where connectorIds.Contains(connector.Id)
            select new
            {
                connector.Id, connector.PublicId, connector.Name,
                PlatformId = platform.PublicId, PlatformName = platform.Name
            }).ToDictionaryAsync(connector => connector.Id, cancellationToken);
        if (applications.Count != applicationIds.Length || connectors.Count != connectorIds.Length)
            throw new InvalidOperationException("No pudieron identificarse todos los destinos declarados del contenedor.");
        return scopes.ToDictionary(scope => scope, scope => new TechnicalAccessDestination(
            applications[scope.ApplicationId].PublicId, applications[scope.ApplicationId].Name,
            connectors[scope.ConnectorId].PublicId, connectors[scope.ConnectorId].Name,
            connectors[scope.ConnectorId].PlatformId, connectors[scope.ConnectorId].PlatformName));
    }

    private async Task<IReadOnlyList<TechnicalAccessCatalogItem>> WithRoleDestinationsAsync(
        IReadOnlyList<TechnicalAccessCatalogItem> items, CancellationToken cancellationToken)
    {
        var destinations = await ReadRoleDestinationsAsync(items.Select(item => item.InternalId).ToArray(), cancellationToken);
        return items.Select(item => item with { Destinations = destinations[item.InternalId] }).ToArray();
    }

    private async Task<long[]> FindRolesByDestinationAsync(Guid? applicationId, Guid? connectorId, CancellationToken cancellationToken,
        long[]? reportRootIds = null)
    {
        long[]? reachable = null;
        if (reportRootIds is not null)
        {
            var visited = reportRootIds.ToHashSet();
            var frontier = reportRootIds;
            while (frontier.Length > 0)
            {
                var children = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                    .Where(relation => frontier.Contains(relation.ReceivingTechnicalRoleId)
                        && relation.ReceivingTechnicalRole != null && !relation.ReceivingTechnicalRole.IsDeleted)
                    .Select(relation => relation.ContributingTechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
                frontier = children.Where(visited.Add).ToArray();
            }
            reachable = visited.ToArray();
        }
        var physicalRoles = _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => !role.IsDeleted && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && (!applicationId.HasValue || role.BusinessApplication!.PublicId == applicationId)
                && (!connectorId.HasValue || role.Connector!.PublicId == connectorId)).Select(role => role.Id);
        if (reachable is not null) physicalRoles = physicalRoles.Where(id => reachable.Contains(id));
        var permissionIds = _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => !permission.IsDeleted
                && (!applicationId.HasValue || permission.BusinessApplication!.PublicId == applicationId)
                && (!connectorId.HasValue || permission.Connector!.PublicId == connectorId)).Select(permission => permission.Id);
        var directRoles = _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(link => permissionIds.Contains(link.TechnicalPermissionId)).Select(link => link.TechnicalRoleId);
        if (reachable is not null) directRoles = directRoles.Where(id => reachable.Contains(id));
        var found = (await physicalRoles.Union(directRoles).ToArrayAsync(cancellationToken)).ToHashSet();
        var pending = found.ToArray();
        while (pending.Length > 0)
        {
            var parentQuery = _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(relation => pending.Contains(relation.ContributingTechnicalRoleId)
                    && relation.ReceivingTechnicalRole != null && !relation.ReceivingTechnicalRole.IsDeleted);
            if (reachable is not null) parentQuery = parentQuery.Where(relation => reachable.Contains(relation.ReceivingTechnicalRoleId));
            var parents = await parentQuery
                .Select(relation => relation.ReceivingTechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
            pending = parents.Where(found.Add).ToArray();
        }
        return found.Order().ToArray();
    }
}
