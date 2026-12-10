using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class ModelApprovalPreview(SataxisDbContext db)
{
    internal async Task<ApprovalPreviewDto> ReadAsync(ExecutionQueueItem item, IReadOnlyList<ModelChangePolicyScope> scopes, CancellationToken ct)
    {
        var result = new List<ApprovalFlowPreviewDto>();
        foreach (var scope in scopes)
        {
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, scope.EntityType, scope.OperationType, ct);
            if (policy.RequiredApprovalCount == 0) continue;
            var levels = policy.ApprovalLevels ?? [];
            var requirement = new ModelChangeApprovalRequirement(scope.OperationType, policy.PolicyId, policy.PolicyName,
                policy.PolicyRowVersion, policy.ExecutionMode, policy.RequiredApprovalCount, policy.AllowRequesterSelfApproval, levels, scope.EntityType);
            var resolution = await new ContextualApproverResolver(db).ResolveModelAsync(item, requirement, ct);
            result.Add(await ApprovalPreviewPresentation.ReadAsync(db,
                AccessTaskOperationLabels.Model(item.JobType, scope.OperationType, scope.EntityType, item.EntityType),
                policy.PolicyName, levels.Count, resolution, ct));
        }
        return new(result);
    }
}
