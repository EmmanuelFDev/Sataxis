using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAccessGovernancePolicyRequest : PutRequest
{
    [JsonRequired, Required] public List<ApprovalPolicyFlowDefinition> Flows { get; set; } = [];
    [JsonRequired, Required, StringLength(128)] public string Code { get; set; } = "";
    [JsonRequired, Required, StringLength(256)] public string Name { get; set; } = "";
    [JsonRequired, Range(0, ApprovalWorkflowRules.MaximumLevels, ErrorMessage = "Se pueden configurar hasta 10 niveles de aprobación.")] public int RequiredApprovalCount { get; set; }
    [JsonRequired, Required, MaxLength(ApprovalWorkflowRules.MaximumLevels, ErrorMessage = "Se pueden configurar hasta 10 niveles de aprobación.")] public List<ApprovalLevelDefinition> ApprovalLevels { get; set; } = [];
    [JsonRequired] public bool RequiresEvidence { get; set; }
    [JsonRequired] public bool AppliesToGrant { get; set; }
    [JsonRequired] public bool AppliesToRevoke { get; set; }
    [JsonRequired, Required(AllowEmptyStrings = true), RegularExpression("^(|Low|Medium|High|Critical)$")] public string MinimumCriticality { get; set; } = "";
    [JsonRequired] public Guid? TechnicalPlatformId { get; set; }
    [JsonRequired] public Guid? BusinessApplicationId { get; set; }
    [JsonRequired] public Guid? ConnectorId { get; set; }
    [JsonRequired, Required(AllowEmptyStrings = true), StringLength(64)] public string ConnectorType { get; set; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true), StringLength(128)] public string TechnicalAction { get; set; } = "";
    [JsonRequired] public Guid? TechnicalRoleId { get; set; }
    [JsonRequired] public Guid? TechnicalPermissionId { get; set; }
    [JsonRequired, Required, RegularExpression("^(Active|Inactive)$")] public string Status { get; set; } = "";
    [JsonRequired] public bool ConfirmGlobalScope { get; set; }

    public SaveAccessGovernancePolicyRequest ToSave() => new(Code, Name,
        RequiredApprovalCount, RequiresEvidence, AppliesToGrant, AppliesToRevoke, MinimumCriticality,
        TechnicalPlatformId, BusinessApplicationId, ConnectorType, TechnicalAction, TechnicalRoleId,
        TechnicalPermissionId, Status, ConnectorId, ApprovalLevels) { OperationReason = OperationReason, Flows = Flows };

    public static PutAccessGovernancePolicyRequest From(AccessGovernancePolicyResponse value) => new()
    {
        RowVersion = value.RowVersion,
        Code = value.Code,
        Name = value.Name,
        RequiredApprovalCount = value.RequiredApprovalCount,
        ApprovalLevels = value.ApprovalLevels?.ToList() ?? [],
        Flows = value.Flows.Where(flow => flow.Operations.Count > 0).ToList(),
        RequiresEvidence = value.RequiresEvidence,
        AppliesToGrant = value.AppliesToGrant,
        AppliesToRevoke = value.AppliesToRevoke,
        MinimumCriticality = value.MinimumCriticality,
        TechnicalPlatformId = value.TechnicalPlatformId,
        BusinessApplicationId = value.BusinessApplicationId,
        ConnectorId = value.ConnectorId,
        ConnectorType = value.ConnectorType,
        TechnicalAction = value.TechnicalAction,
        TechnicalRoleId = value.TechnicalRoleId,
        TechnicalPermissionId = value.TechnicalPermissionId,
        Status = value.Status,
    };
}
