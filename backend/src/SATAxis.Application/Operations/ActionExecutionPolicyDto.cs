using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ActionExecutionPolicyDto(
    string EntityType,
    string OperationType,
    string Mode,
    int RequiredApprovalCount,
    string Status,
    Guid? PolicyId,
    IReadOnlyList<string> AllowedModes
)
{
    public string? PolicyEntityType { get; init; }
    public string? PolicyOperationType { get; init; }
    public string? EntityLabel { get; init; }
    public string? OperationLabel { get; init; }
    public bool IsShared { get; init; }
    public string OperationReasonMode { get; init; } = nameof(global::SATAxis.Application.Operations.OperationReasonMode.Optional);
    public bool OperationReasonRequiredByApproval { get; init; }
}
