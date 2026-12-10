using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class SecurityDefinitionPermissions
{
    internal static async Task<IReadOnlyList<string>?> RequireAsync(IResourcePermissionEvaluator? evaluator, string entity,
        IEnumerable<string> operations, CancellationToken ct)
    {
        if (evaluator is null) return null;
        var keys = operations.Select(operation => operation switch
        {
            ExecutionOperationTypes.UpdateSystemAssignments => SysUserPermissions.UpdateSystemAssignments,
            ExecutionOperationTypes.UpdateSystemGroups => SysGroupPermissions.UpdateSystemRoles,
            _ => ResourcePermissionCatalog.Key(entity, operation)
        }).Prepend(ResourcePermissionCatalog.Key(entity, "Read")).Distinct(StringComparer.Ordinal).ToArray();
        await evaluator.RequireAsync(keys, ct);
        return keys;
    }
}
