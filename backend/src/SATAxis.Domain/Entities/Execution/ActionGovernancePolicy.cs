using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Política que define cómo se ejecuta una acción del modelo y cuántas aprobaciones independientes requiere.
/// </summary>
public sealed class ActionGovernancePolicy : PublicEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string OperationType { get; set; } = string.Empty;
    public List<ActionGovernancePolicyOperation> Operations { get; } = [];
    public string ExecutionMode { get; set; } = "Governed";
    public string OperationReasonMode { get; set; } = "Inherit";
    public int RequiredApprovalCount { get; set; }
    public List<ApprovalPolicyFlowDefinition> Flows { get; set; } = [];

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<ApprovalLevelDefinition> ApprovalLevels
    {
        get => Flows.Count == 1 ? Flows[0].Levels : [];
        set => Flows = ApprovalPolicyFlows.FromSharedLevels(value);
    }
    public string Status { get; set; } = GovernancePolicyStatuses.Inactive;

    public List<string> ReadOperationTypes() => Operations.Select(operation => operation.OperationType)
        .Order(StringComparer.Ordinal).ToList();
}
