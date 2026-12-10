using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Política de gobierno para otorgar o revocar accesos. Se aplica la más específica para cada operación.
/// </summary>
public sealed class AccessGovernancePolicy : PublicEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int RequiredApprovalCount { get; set; }
    public List<ApprovalPolicyFlowDefinition> Flows { get; set; } = [];

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<ApprovalLevelDefinition> ApprovalLevels
    {
        get => Flows.Count == 1 ? Flows[0].Levels : [];
        set => Flows = ApprovalPolicyFlows.FromSharedLevels(value);
    }
    public bool RequiresEvidence { get; set; }
    public bool AppliesToGrant { get; set; } = true;
    public bool AppliesToRevoke { get; set; } = true;
    public string MinimumCriticality { get; set; } = string.Empty;
    public long? TechnicalPlatformId { get; set; }
    public long? BusinessApplicationId { get; set; }
    public string ConnectorType { get; set; } = string.Empty;
    public long? ConnectorId { get; set; }
    public string TechnicalAction { get; set; } = string.Empty;
    public long? TechnicalRoleId { get; set; }
    public long? TechnicalPermissionId { get; set; }
    public string Status { get; set; } = "Inactive";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Connector? Connector { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
