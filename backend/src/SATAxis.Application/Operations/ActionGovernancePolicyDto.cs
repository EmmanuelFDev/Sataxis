using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ActionGovernancePolicyDto(
    Guid Id,
    string Code,
    string Name,
    string EntityType,
    string OperationType,
    string ExecutionMode,
    int RequiredApprovalCount,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt
)
{
    public List<ApprovalPolicyFlowDefinition> Flows { get; init; } = [];
    public List<string> OperationTypes { get; init; } = [];
    public byte[] RowVersion { get; init; } = [];
    public List<ApprovalLevelDefinition> ApprovalLevels { get; init; } = [];
    public string OperationReasonMode { get; init; } = "Inherit";
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
