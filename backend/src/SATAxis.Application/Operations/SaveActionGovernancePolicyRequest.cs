using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveActionGovernancePolicyRequest(
    string Code,
    string Name,
    string EntityType,
    string OperationType,
    string? ExecutionMode,
    int RequiredApprovalCount,
    string? Status = null,
    List<ApprovalLevelDefinition>? ApprovalLevels = null,
    string OperationReasonMode = "Inherit"
)
{
    public List<ApprovalPolicyFlowDefinition>? Flows { get; init; }
    public List<string>? OperationTypes { get; init; }

    public IReadOnlyList<string> SelectedOperations() => OperationTypes ?? [OperationType];

    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
}
