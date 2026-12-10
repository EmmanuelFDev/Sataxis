using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    // La ficha y la fotografía conservan la composición persistida aunque su ámbito esté inactivo.
    // El catálogo de selección filtra efectividad y no sirve para reconstruir esa fotografía.
    private async Task<IReadOnlyList<TechnicalAccessCatalogItem>> ReadRoleModelItemsAsync(
        IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        var items = await (
            from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on role.BusinessApplicationId equals application.Id into applications
            from application in applications.DefaultIfEmpty()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id into connectors
            from connector in connectors.DefaultIfEmpty()
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnectionId equals connection.Id into connections
            from connection in connections.DefaultIfEmpty()
            join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connection.TechnicalPlatformId equals platform.Id into platforms
            from platform in platforms.DefaultIfEmpty()
            where ids.Contains(role.Id)
            orderby role.Id
            select new TechnicalAccessCatalogItem(role.PublicId, role.Code, role.Name, role.Description,
                role.Status, role.Criticality, platform == null ? null : platform.PublicId, platform == null ? null : platform.Name,
                application == null ? null : application.PublicId, application == null ? null : application.Name,
                connector == null ? null : connector.PublicId, connector == null ? null : connector.Name, "TechnicalRole",
                role.Id, platform == null ? null : platform.Id, role.BusinessApplicationId, role.ConnectorId)
                { MaterializationMode = role.MaterializationMode }).ToListAsync(cancellationToken);
        var currentIds = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => ids.Contains(role.Id) && !role.IsDeleted).Select(role => role.Id).ToArrayAsync(cancellationToken);
        var destinations = await new TechnicalAccessCatalogService(_db).ReadRoleDestinationsAsync(currentIds, cancellationToken);
        return items.Select(item => item with { Destinations = destinations.GetValueOrDefault(item.InternalId) ?? [] }).ToArray();
    }

    private async Task<IReadOnlyList<TechnicalAccessCatalogItem>> ReadPermissionModelItemsAsync(
        IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        return await (
            from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on permission.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnectionId equals connection.Id
            join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connection.TechnicalPlatformId equals platform.Id
            where ids.Contains(permission.Id)
            orderby permission.Id
            select new TechnicalAccessCatalogItem(permission.PublicId, permission.Code, permission.Name, permission.Description,
                permission.Status, permission.Criticality, platform.PublicId, platform.Name, application.PublicId,
                application.Name, connector.PublicId, connector.Name, "TechnicalPermission",
                permission.Id, platform.Id, application.Id, connector.Id)).ToListAsync(cancellationToken);
    }
}
