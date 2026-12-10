namespace SATAxis.Application.DynamicQueries;

public sealed class ActionGovernancePolicyDynamicQueryDto : DynamicPublicEntityDto
{
    public List<SATAxis.Domain.Entities.ApprovalPolicyFlowDefinition> Flows { get; init; } = [];
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string EntityType { get; init; } = string.Empty;
    public string OperationType { get; init; } = string.Empty;
    public List<ActionGovernancePolicyOperationDynamicQueryDto> Operations { get; init; } = [];
    public string ExecutionMode { get; init; } = string.Empty;
    public string OperationReasonMode { get; init; } = "Inherit";
    public int RequiredApprovalCount { get; init; }
    public string Status { get; init; } = string.Empty;
}

public sealed class ActionGovernancePolicyOperationDynamicQueryDto
{
    public string OperationType { get; init; } = string.Empty;
}
