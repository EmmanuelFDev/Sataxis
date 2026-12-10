using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ModelChangeApprovalRequirement(
    string OperationType,
    Guid? PolicyId,
    string PolicyName,
    string? PolicyRowVersion,
    string ExecutionMode,
    int RequiredApprovalCount,
    bool AllowRequesterSelfApproval,
    IReadOnlyList<ApprovalLevelDefinition> ApprovalLevels,
    string? EntityType = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string FlowKey => EntityType is null ? OperationType : new ModelChangePolicyScope(EntityType, OperationType).Key;
}
