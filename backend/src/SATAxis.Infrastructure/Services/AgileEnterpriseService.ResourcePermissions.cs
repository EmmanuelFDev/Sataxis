using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Agile;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    private async Task<IReadOnlyList<string>?> RequireAssignmentCreationAsync(string kind, SavePersonAgileRoleAssignmentRequest request, CancellationToken ct)
    {
        if (_permissions is null || _currentSysUser?.SysUserPublicId is null) return null;
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            PersonPermissions.Read,
            ResourcePermissionCatalog.Key(nameof(Person), "AssignAgileRoleIn" + kind)
        };
        if (request.Exclusions is not null) keys.Add(PersonPermissions.ManageAccessExclusions);
        keys.UnionWith(CatalogResourcePermissions.ForLogicalAccountDecisions(request.LogicalAccountDecisions));
        await _permissions.RequireAsync(keys, ct);
        return keys.ToArray();
    }

    private async Task<IReadOnlyList<string>?> RequireAssignmentPlanAsync(string operation, JsonObject before,
        JsonObject after, AgileAssignmentPlanRequest request, CancellationToken ct)
    {
        if (_permissions is null || _currentSysUser?.SysUserPublicId is null) return null;
        var payload = JsonSerializer.SerializeToElement(new
        {
            operationVariant = operation,
            beforeJson = before.ToJsonString(),
            afterJson = after.ToJsonString()
        });
        var scopes = ModelBusinessActionScopes.Resolve(
            [new(nameof(PersonAgileRoleAssignment), ExecutionOperationTypes.UpdateAttributes)], payload);
        var keys = scopes.Select(scope => ResourcePermissionCatalog.Key(scope.EntityType, scope.OperationType))
            .Prepend(PersonPermissions.Read)
            .Concat(CatalogResourcePermissions.ForLogicalAccountDecisions(request.LogicalAccountDecisions))
            .Distinct(StringComparer.Ordinal).ToArray();
        await _permissions.RequireAsync(keys, ct);
        return keys;
    }
}
