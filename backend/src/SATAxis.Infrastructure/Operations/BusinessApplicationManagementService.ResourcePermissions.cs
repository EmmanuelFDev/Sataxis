using SATAxis.Application.Operations;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    private async Task<IReadOnlyList<string>?> RequireApplicationScopesAsync(IEnumerable<ModelChangePolicyScope> scopes,
        IReadOnlyCollection<string> technicalGrants, CancellationToken ct)
    {
        if (_permissions is null) return null;
        var keys = new HashSet<string>(technicalGrants, StringComparer.Ordinal) { BusinessApplicationPermissions.Read };
        foreach (var scope in scopes.Select(scope => ModelBusinessActionScopes.Resolve(scope))
                     .Where(scope => scope.EntityType is nameof(BusinessApplication) or nameof(TechnicalRole) or nameof(TechnicalPermission)))
        {
            keys.Add(ResourcePermissionCatalog.Key(scope.EntityType, "Read"));
            keys.Add(ResourcePermissionCatalog.Key(scope.EntityType, scope.OperationType));
        }
        await _permissions.RequireAsync(keys, ct);
        return keys.Order(StringComparer.Ordinal).ToArray();
    }
}
