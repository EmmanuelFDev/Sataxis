using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class PositionAccessModelService : IPositionAccessModelService
{
    private readonly SataxisDbContext _db;

    public PositionAccessModelService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<PositionAccessModelReadModel?> GetAsync(
        Guid positionId,
        CancellationToken cancellationToken = default
    )
    {
        var position = await _db.Positions.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicId == positionId && !x.IsDeleted, cancellationToken);
        if (position is null)
        {
            return null;
        }

        var laborRoleIds = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PositionId == position.Id && !x.IsDeleted
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.LaborRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var roleRequirements = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => laborRoleIds.Contains(x.LaborRoleId) && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var directRequirements = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => laborRoleIds.Contains(x.LaborRoleId) && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var roleIds = roleRequirements.Select(x => x.TechnicalRoleId).Distinct().ToArray();
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var directPermissionIds = directRequirements.Select(x => x.TechnicalPermissionId).Distinct().ToArray();
        var rolePermissionRows = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        var inheritedPermissionIds = rolePermissionRows.Select(x => x.TechnicalPermissionId)
            .Where(x => !directPermissionIds.Contains(x)).Distinct().ToArray();
        var allPermissionIds = directPermissionIds.Concat(inheritedPermissionIds).Distinct().ToArray();
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => allPermissionIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var laborRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .Where(x => laborRoleIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var businessApplicationIds = roles.Values.Select(x => x.BusinessApplicationId).OfType<long>()
            .Concat(permissions.Values.Select(x => x.BusinessApplicationId))
            .Distinct().ToArray();
        var connectorIds = roles.Values.Select(x => x.ConnectorId).OfType<long>()
            .Concat(permissions.Values.Select(x => x.ConnectorId))
            .Distinct().ToArray();
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => connectorIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatformIds = connectors.Values
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .Distinct().ToArray();
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => businessApplicationIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(x => technicalPlatformIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        string PlatformName(
            long? businessApplicationId,
            long? technicalPlatformId
        )
        {
            var app = businessApplicationId.HasValue && applications.TryGetValue(businessApplicationId.Value, out var application)
                ? application.Name
                : null;
            var platform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatform)
                ? technicalPlatform.Name
                : null;
            return app is not null && platform is not null ? $"{app} · {platform}" : app ?? platform ?? string.Empty;
        }

        Guid? LaborRolePublicId(
            long id
        )
        {
            return laborRoles.TryGetValue(id, out var item) ? item.PublicId : null;
        }
        Guid? ApplicationPublicId(
            long? id
        )
        {
            return id.HasValue && applications.TryGetValue(id.Value, out var item) ? item.PublicId : null;
        }
        Guid? TechnicalPlatformPublicId(
            long? id
        )
        {
            return id.HasValue && technicalPlatforms.TryGetValue(id.Value, out var item) ? item.PublicId : null;
        }
        Guid? ConnectorPublicId(
            long? id
        )
        {
            return id.HasValue && connectors.TryGetValue(id.Value, out var item) ? item.PublicId : null;
        }

        Dictionary<string, object?> PermissionRow(
            long laborRoleId,
            TechnicalPermission permission,
            long? technicalPlatformId,
            string source,
            string sourceType
        )
        {
            return Row(
                ("id", permission.PublicId),
                ("positionId", position.PublicId),
                ("laborRoleId", LaborRolePublicId(laborRoleId)),
                ("laborRoleName", laborRoles.GetValueOrDefault(laborRoleId)?.Name),
                ("technicalPermissionId", permission.PublicId),
                ("technicalPlatformId", TechnicalPlatformPublicId(technicalPlatformId)),
                ("businessApplicationId", ApplicationPublicId(permission.BusinessApplicationId)),
                ("connectorId", ConnectorPublicId(permission.ConnectorId)),
                ("isRequired", true), ("isAllowed", true), ("isForbidden", false),
                ("criticality", permission.Criticality), ("source", source), ("status", "Active"),
                ("permissionCode", permission.Code), ("permissionName", permission.Name),
                ("code", permission.Code), ("name", permission.Name), ("permissionType", permission.Action),
                ("applicationName", applications.GetValueOrDefault(permission.BusinessApplicationId)?.Name),
                ("technicalPlatformName", technicalPlatformId.HasValue ? technicalPlatforms.GetValueOrDefault(technicalPlatformId.Value)?.Name : null),
                ("platformName", PlatformName(permission.BusinessApplicationId, technicalPlatformId)),
                ("sourceType", sourceType));
        }

        var roleRows = roleRequirements
            .Where(x => roles.ContainsKey(x.TechnicalRoleId))
            .GroupBy(x => new { x.LaborRoleId, x.TechnicalRoleId }).Select(x => x.First())
            .Select(requirement =>
            {
                var role = roles[requirement.TechnicalRoleId];
                var technicalPlatformId = role.ConnectorId.HasValue ? connectors.GetValueOrDefault(role.ConnectorId.Value)?.TechnicalConnection.TechnicalPlatformId : null;
                return (IReadOnlyDictionary<string, object?>)Row(
                    ("id", role.PublicId),
                    ("positionId", position.PublicId),
                    ("laborRoleId", LaborRolePublicId(requirement.LaborRoleId)),
                    ("laborRoleName", laborRoles.GetValueOrDefault(requirement.LaborRoleId)?.Name),
                    ("technicalRoleId", role.PublicId),
                    ("technicalPlatformId", TechnicalPlatformPublicId(technicalPlatformId)),
                    ("businessApplicationId", ApplicationPublicId(role.BusinessApplicationId)),
                    ("connectorId", ConnectorPublicId(role.ConnectorId)),
                    ("isRequired", true), ("isAllowed", true), ("isForbidden", false),
                    ("criticality", role.Criticality), ("source", "Rol laboral"), ("status", "Active"),
                    ("roleCode", role.Code), ("roleName", role.Name), ("code", role.Code), ("name", role.Name),
                    ("applicationName", role.BusinessApplicationId.HasValue ? applications.GetValueOrDefault(role.BusinessApplicationId.Value)?.Name : null),
                    ("technicalPlatformName", technicalPlatformId.HasValue ? technicalPlatforms.GetValueOrDefault(technicalPlatformId.Value)?.Name : null),
                    ("platformName", PlatformName(role.BusinessApplicationId, technicalPlatformId)));
            }).OrderBy(x => Convert.ToString(x["roleName"])).ToList();

        var directRows = directRequirements
            .Where(x => permissions.ContainsKey(x.TechnicalPermissionId))
            .GroupBy(x => new { x.LaborRoleId, x.TechnicalPermissionId }).Select(x => x.First())
            .Select(requirement =>
            {
                var permission = permissions[requirement.TechnicalPermissionId];
                var technicalPlatformId = connectors.GetValueOrDefault(permission.ConnectorId)?.TechnicalConnection.TechnicalPlatformId;
                return PermissionRow(
                    requirement.LaborRoleId,
                    permission,
                    technicalPlatformId,
                    "Rol laboral",
                    "DirectFromLaborRole");
            })
            .OrderBy(x => Convert.ToString(x["permissionName"]))
            .Cast<IReadOnlyDictionary<string, object?>>()
            .ToList();

        var inheritedRows = rolePermissionRows
            .Where(x => inheritedPermissionIds.Contains(x.TechnicalPermissionId)
                        && permissions.ContainsKey(x.TechnicalPermissionId)
                        && roles.ContainsKey(x.TechnicalRoleId))
            .GroupBy(x => x.TechnicalPermissionId).Select(x => x.First())
            .Select(link =>
            {
                var permission = permissions[link.TechnicalPermissionId];
                var role = roles[link.TechnicalRoleId];
                var technicalPlatformId = connectors.GetValueOrDefault(permission.ConnectorId)?.TechnicalConnection.TechnicalPlatformId;
                return (IReadOnlyDictionary<string, object?>)Row(
                    ("id", permission.PublicId),
                    ("technicalPermissionId", permission.PublicId),
                    ("technicalRoleId", role.PublicId),
                    ("roleName", role.Name), ("roleCode", role.Code),
                    ("technicalPlatformId", TechnicalPlatformPublicId(technicalPlatformId)),
                    ("businessApplicationId", ApplicationPublicId(permission.BusinessApplicationId)),
                    ("connectorId", ConnectorPublicId(permission.ConnectorId)),
                    ("permissionCode", permission.Code), ("permissionName", permission.Name),
                    ("code", permission.Code), ("name", permission.Name), ("permissionType", permission.Action),
                    ("applicationName", applications.GetValueOrDefault(permission.BusinessApplicationId)?.Name),
                    ("technicalPlatformName", technicalPlatformId.HasValue ? technicalPlatforms.GetValueOrDefault(technicalPlatformId.Value)?.Name : null),
                    ("platformName", PlatformName(permission.BusinessApplicationId, technicalPlatformId)),
                    ("sourceType", "InheritedFromRole"));
            }).OrderBy(x => Convert.ToString(x["permissionName"])).ToList();

        var rolePermissionResult = rolePermissionRows
            .Where(x => roles.ContainsKey(x.TechnicalRoleId) && permissions.ContainsKey(x.TechnicalPermissionId))
            .Select(x => (IReadOnlyDictionary<string, object?>)Row(
                ("technicalRoleId", roles[x.TechnicalRoleId].PublicId),
                ("technicalPermissionId", permissions[x.TechnicalPermissionId].PublicId)))
            .ToList();

        return new PositionAccessModelReadModel(
            Row(
                ("id", position.PublicId),
                ("code", position.Code), ("name", position.Name), ("description", position.Description),
                ("criticality", position.Criticality), ("status", position.Status)),
            roleRows,
            directRows,
            inheritedRows,
            rolePermissionResult,
            new PositionAccessModelCounts(roleRows.Count, directRows.Count, inheritedRows.Count));
    }

    private static Dictionary<string, object?> Row(
        params (string Key, object? Value)[] values
    )
    {
        return values.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }
}
