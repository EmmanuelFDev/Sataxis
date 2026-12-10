using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessGovernancePolicyService
{
    internal async Task<(IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> Sources, EffectiveAccessGovernancePolicyDto Policy)>
        ResolveForHistoricalTaskAsync(AccessRemediationTask task, IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> currentSources,
            long personId, long? originId, CancellationToken cancellationToken)
    {
        var sources = AccessImpactService.DeserializeAssignmentSources(task.AssignmentSourcesSnapshotJson)
            .Concat(currentSources).Distinct().ToArray();
        var scopeService = new PolicyAccessReconciliationExecutionScopeService(_db);
        var scopes = (await scopeService.ReadAuthorizedTaskScopesAsync(task, personId, TechnicalPermissionOperationTypes.Revoke, cancellationToken)).ToList();
        if (originId.HasValue && await scopeService.ReadOriginScopeAsync(originId.Value, personId, cancellationToken) is { } currentScope
            && currentScope.AllowsPhysicalOperation(task.AccountId ?? 0, task.TechnicalRoleId, task.TechnicalPermissionId, TechnicalPermissionOperationTypes.Revoke))
            scopes.Add(currentScope);
        var policy = await ResolveForHistoricalSourcesAsync(sources, task.TechnicalRoleId, task.TechnicalPermissionId,
            TechnicalPermissionOperationTypes.Revoke, cancellationToken, scopes);
        return (sources, policy);
    }

    internal async Task<EffectiveAccessGovernancePolicyDto> ResolveForHistoricalOriginAsync(
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources, long? targetRoleId, long? targetPermissionId,
        string operation, long personId, long? originId, CancellationToken cancellationToken)
    {
        var scope = originId.HasValue
            ? await new PolicyAccessReconciliationExecutionScopeService(_db).ReadOriginScopeAsync(originId.Value, personId, cancellationToken)
            : null;
        return await ResolveForHistoricalSourcesAsync(sources, targetRoleId, targetPermissionId, operation,
            cancellationToken, scope is null ? [] : [scope]);
    }

    internal async Task<EffectiveAccessGovernancePolicyDto> ResolveForHistoricalSourcesAsync(
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources, long? targetRoleId, long? targetPermissionId,
        string operation, CancellationToken cancellationToken, IReadOnlyCollection<PolicyAccessReconciliationScope>? frozenScopes = null)
    {
        // Las causas y caminos históricos siguen en el plan de ejecución. No amplían la política del destino solicitado.
        var roleIds = targetRoleId.HasValue ? new[] { targetRoleId.Value } : [];
        var permissionIds = targetPermissionId.HasValue ? new[] { targetPermissionId.Value } : [];
        var targets = await LoadTargetsAsync(cancellationToken, roleIds.ToArray(), permissionIds.ToArray());
        return ResolveForTargets(await LoadActivePoliciesAsync(cancellationToken), targets, operation);
    }
}
