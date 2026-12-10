using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService
{
    private async Task<IReadOnlyList<TechnicalAccessCatalogItem>> TechnicalDefinitionsAsync(
        bool roles, long[] ids, CancellationToken cancellationToken)
    {
        var definitions = new List<TechnicalAccessCatalogItem>();
        foreach (var batch in ids.Chunk(1000))
            definitions.AddRange(roles
                ? await technicalCatalog.GetTechnicalRolesByInternalIdsAsync(batch, cancellationToken)
                : await technicalCatalog.GetTechnicalPermissionsByInternalIdsAsync(batch, cancellationToken));
        // El acceso esperado lo determina el modelo canónico, no la presencia del vínculo de catálogo.
        var missing = ids.Except(definitions.Select(item => item.InternalId)).ToArray();
        if (missing.Length == 0) return definitions;
        if (roles)
            definitions.AddRange(await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(role => !role.IsDeleted && missing.Contains(role.Id))
                .Select(role => new TechnicalAccessCatalogItem(role.PublicId, role.Code, role.Name,
                    role.Description, role.Status, role.Criticality,
                    role.Connector!.TechnicalConnection!.TechnicalPlatform!.PublicId,
                    role.Connector.TechnicalConnection.TechnicalPlatform.Name,
                    role.BusinessApplication!.PublicId, role.BusinessApplication.Name,
                    role.Connector.PublicId, role.Connector.Name, "TechnicalRole", role.Id,
                    role.Connector.TechnicalConnection.TechnicalPlatformId, role.BusinessApplicationId, role.ConnectorId))
                .ToListAsync(cancellationToken));
        else
            definitions.AddRange(await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(permission => !permission.IsDeleted && missing.Contains(permission.Id))
                .Select(permission => new TechnicalAccessCatalogItem(permission.PublicId, permission.Code, permission.Name,
                    permission.Description, permission.Status, permission.Criticality,
                    permission.Connector!.TechnicalConnection!.TechnicalPlatform!.PublicId,
                    permission.Connector.TechnicalConnection.TechnicalPlatform.Name,
                    permission.BusinessApplication!.PublicId, permission.BusinessApplication.Name,
                    permission.Connector.PublicId, permission.Connector.Name, "TechnicalPermission", permission.Id,
                    permission.Connector.TechnicalConnection.TechnicalPlatformId, permission.BusinessApplicationId, permission.ConnectorId))
                .ToListAsync(cancellationToken));
        return definitions;
    }
}
