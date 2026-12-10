using System.Text.Json.Serialization;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AccessGovernancePolicyDefinition(
    [property: JsonRequired] string Code, [property: JsonRequired] string Name,
    [property: JsonRequired] int RequiredApprovalCount, [property: JsonRequired] List<ApprovalLevelDefinition> ApprovalLevels,
    [property: JsonRequired] bool RequiresEvidence, [property: JsonRequired] bool AppliesToGrant,
    [property: JsonRequired] bool AppliesToRevoke, [property: JsonRequired] string MinimumCriticality,
    [property: JsonRequired] Guid? TechnicalPlatformId, [property: JsonRequired] Guid? BusinessApplicationId,
    [property: JsonRequired] Guid? ConnectorId, [property: JsonRequired] string ConnectorType,
    [property: JsonRequired] string TechnicalAction, [property: JsonRequired] Guid? TechnicalRoleId,
    [property: JsonRequired] Guid? TechnicalPermissionId, [property: JsonRequired] string Status,
    [property: JsonRequired] bool IsDeleted = false)
{
    public List<ApprovalPolicyFlowDefinition>? Flows { get; init; }

    internal static AccessGovernancePolicyDefinition From(PutAccessGovernancePolicyRequest value) => new(value.Code, value.Name,
        value.RequiredApprovalCount, value.ApprovalLevels.ToList(), value.RequiresEvidence, value.AppliesToGrant, value.AppliesToRevoke,
        value.MinimumCriticality, value.TechnicalPlatformId, value.BusinessApplicationId, value.ConnectorId,
        value.ConnectorType, value.TechnicalAction, value.TechnicalRoleId, value.TechnicalPermissionId, value.Status) { Flows = value.Flows };

    internal PutAccessGovernancePolicyRequest ToRequest(byte[] version, bool confirmGlobalScope = false) => new()
    {
        RowVersion = version, Code = Code, Name = Name, RequiredApprovalCount = RequiredApprovalCount,
        ApprovalLevels = ApprovalLevels.ToList(), Flows = Flows?.ToList() ?? [], RequiresEvidence = RequiresEvidence, AppliesToGrant = AppliesToGrant,
        AppliesToRevoke = AppliesToRevoke, MinimumCriticality = MinimumCriticality, TechnicalPlatformId = TechnicalPlatformId,
        BusinessApplicationId = BusinessApplicationId, ConnectorId = ConnectorId, ConnectorType = ConnectorType,
        TechnicalAction = TechnicalAction, TechnicalRoleId = TechnicalRoleId, TechnicalPermissionId = TechnicalPermissionId,
        Status = Status, ConfirmGlobalScope = confirmGlobalScope
    };
}
