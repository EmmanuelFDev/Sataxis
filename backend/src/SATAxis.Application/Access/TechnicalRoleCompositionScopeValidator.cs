using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

/// <summary>
/// Valida los destinos declarados de la composición, independientemente del alcance de ejecución.
/// </summary>
public static class TechnicalRoleCompositionScopeValidator
{
    public static void Validate(
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, TechnicalPermission> permissions,
        IReadOnlyCollection<TechnicalRolePermission> rolePermissions,
        IReadOnlyCollection<TechnicalRoleComposition> relations)
        => ResolveDestinations(roles, permissions, rolePermissions, relations);

    public static IReadOnlyDictionary<long, IReadOnlySet<(long ApplicationId, long ConnectorId)>> ResolveDestinations(
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, TechnicalPermission> permissions,
        IReadOnlyCollection<TechnicalRolePermission> rolePermissions,
        IReadOnlyCollection<TechnicalRoleComposition> relations)
    {
        var permissionsByRole = rolePermissions.ToLookup(link => link.TechnicalRoleId);
        var childrenByRole = relations.ToLookup(relation => relation.ReceivingTechnicalRoleId);
        var scopesByRole = new Dictionary<long, HashSet<(long ApplicationId, long ConnectorId)>>();
        var path = new List<long>();
        var visiting = new HashSet<long>();

        HashSet<(long ApplicationId, long ConnectorId)> ResolveScopes(long roleId)
        {
            if (scopesByRole.TryGetValue(roleId, out var cached)) return cached;
            if (!visiting.Add(roleId))
                throw new InvalidOperationException($"La composición de Roles Técnicos contiene un ciclo: {string.Join(" -> ", path.Append(roleId))}.");

            path.Add(roleId);
            var role = roles[roleId];
            var scopes = new HashSet<(long ApplicationId, long ConnectorId)>();
            var isPhysical = TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
                == TechnicalRoleMaterializationModes.PlatformEntitlement;
            (long ApplicationId, long ConnectorId)? physicalScope = isPhysical
                ? (role.BusinessApplicationId ?? throw new InvalidOperationException("Un Rol Técnico físico requiere Aplicación."),
                    role.ConnectorId ?? throw new InvalidOperationException("Un Rol Técnico físico requiere Conector.")) : null;
            if (physicalScope.HasValue) scopes.Add(physicalScope.Value);
            foreach (var link in permissionsByRole[roleId])
            {
                var permission = permissions[link.TechnicalPermissionId];
                scopes.Add((permission.BusinessApplicationId, permission.ConnectorId));
            }
            foreach (var relation in childrenByRole[roleId])
                scopes.UnionWith(ResolveScopes(relation.ContributingTechnicalRoleId));

            if (physicalScope.HasValue && scopes.Any(scope => scope != physicalScope.Value))
                throw new InvalidOperationException($"Los contenidos del Rol Técnico físico {roleId} deben pertenecer a la misma Aplicación y al mismo Conector, también a través de contenedores lógicos.");

            path.RemoveAt(path.Count - 1);
            visiting.Remove(roleId);
            scopesByRole.Add(roleId, scopes);
            return scopes;
        }

        foreach (var roleId in roles.Keys.OrderBy(id => id)) ResolveScopes(roleId);

        return scopesByRole.ToDictionary(pair => pair.Key,
            pair => (IReadOnlySet<(long ApplicationId, long ConnectorId)>)pair.Value);
    }
}
