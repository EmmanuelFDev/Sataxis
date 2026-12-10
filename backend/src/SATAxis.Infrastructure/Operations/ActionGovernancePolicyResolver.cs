using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ActionGovernancePolicyResolver
{
    public static async Task<ResolvedActionGovernancePolicy> ResolveAsync(
        SataxisDbContext db,
        string entityType,
        string operationType,
        CancellationToken cancellationToken)
    {
        var scope = ModelBusinessActionScopes.Resolve(new(entityType, operationType));
        var definition = ModelActionExecutionPolicies.Find(scope.EntityType, scope.OperationType)
            ?? throw new InvalidOperationException($"La acción {entityType}/{operationType} no pertenece al catálogo configurable.");
        var policy = await db.ActionGovernancePolicyOperations
            .AsNoTracking()
            .IgnoreAutoIncludes()
            .Where(x => x.ActiveEntityType == definition.EntityType
                        && x.OperationType == definition.OperationType
                        && x.Policy.Status == GovernancePolicyStatuses.Active)
            .Select(x => x.Policy)
            .FirstOrDefaultAsync(cancellationToken);
        var levels = policy is null ? [] : ApprovalPolicyFlows.ForOperation(policy.Flows, definition.OperationType);
        var configuredReasonMode = policy?.OperationReasonMode ?? "Inherit";
        if (!Enum.TryParse<ActionOperationReasonMode>(configuredReasonMode, out var reasonMode)
            || !Enum.IsDefined(reasonMode) || reasonMode.ToString() != configuredReasonMode)
            throw new InvalidOperationException("El modo de motivo de la política de cambio no es válido.");
        return new ResolvedActionGovernancePolicy(
            policy?.PublicId,
            levels.Count > 0 ? ActionExecutionModes.Governed : definition.Mode,
            policy is null ? definition.RequiredApprovalCount : levels.Count,
            await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(db, cancellationToken),
            policy?.Name ?? $"Política predeterminada {definition.EntityType}/{definition.OperationType}",
            levels,
            policy is null ? null : Convert.ToBase64String(policy.RowVersion),
            reasonMode);
    }
}
