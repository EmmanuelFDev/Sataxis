using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutActionGovernancePolicyRequest : PutRequest, IJsonOnDeserialized
{
    [JsonRequired, Required] public List<ApprovalPolicyFlowDefinition> Flows { get; set; } = [];
    [JsonRequired, Required, StringLength(128)] public string Code { get; set; } = "";
    [JsonRequired, Required, StringLength(256)] public string Name { get; set; } = "";
    [JsonRequired, Required] public string EntityType { get; set; } = "";
    public string? OperationType { get; set; }
    public List<string>? OperationTypes { get; set; }
    [Required, RegularExpression("^(Immediate|Governed)$")] public string ExecutionMode { get; set; } = ActionExecutionModes.Governed;
    [JsonRequired, Required, RegularExpression("^(Inherit|Hidden|Optional|Required)$")] public string OperationReasonMode { get; set; } = "Inherit";
    [JsonRequired, Range(0, ApprovalWorkflowRules.MaximumLevels, ErrorMessage = "Se pueden configurar hasta 10 niveles de aprobación.")] public int RequiredApprovalCount { get; set; }
    [JsonRequired, Required, MaxLength(ApprovalWorkflowRules.MaximumLevels, ErrorMessage = "Se pueden configurar hasta 10 niveles de aprobación.")] public List<ApprovalLevelDefinition> ApprovalLevels { get; set; } = [];
    [JsonRequired, Required, RegularExpression("^(Active|Inactive)$")] public string Status { get; set; } = "";

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (OperationTypes is null && string.IsNullOrWhiteSpace(OperationType))
            throw new JsonException("Debe indicar las operaciones de la política de cambio.");
    }

    public SaveActionGovernancePolicyRequest ToSave()
    {
        var replacesSingular = RequestedProperties?.Contains("operationType", StringComparer.OrdinalIgnoreCase) == true
            && !RequestedProperties.Contains("operationTypes", StringComparer.OrdinalIgnoreCase);
        // En un PATCH de niveles, el flujo compartido previo representa los mismos datos.
        var updatesSharedLevels = Flows is [{ Id: var id, Operations.Count: 0 }] && id == Guid.Empty
            && RequestedProperties?.Contains("approvalLevels", StringComparer.OrdinalIgnoreCase) == true
            && !RequestedProperties.Contains("flows", StringComparer.OrdinalIgnoreCase);
        return new(Code, Name, EntityType, OperationType ?? "", ExecutionMode, RequiredApprovalCount, Status,
            ApprovalLevels, OperationReasonMode)
        {
            Flows = updatesSharedLevels ? [] : Flows,
            OperationReason = OperationReason,
            OperationTypes = replacesSingular ? null : OperationTypes
        };
    }
}
