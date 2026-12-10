using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAccessGovernancePolicyRequest(
    string Code,
    string Name,
    int RequiredApprovalCount,
    bool RequiresEvidence,
    bool AppliesToGrant,
    bool AppliesToRevoke,
    string MinimumCriticality,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    string ConnectorType,
    string TechnicalAction,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    string Status,
    Guid? ConnectorId = null,
    List<ApprovalLevelDefinition>? ApprovalLevels = null
)
{
    public List<ApprovalPolicyFlowDefinition>? Flows { get; init; }
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
}
