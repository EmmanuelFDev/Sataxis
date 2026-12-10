namespace SATAxis.Application.DynamicQueries;

public sealed class AccessGovernancePolicyDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int RequiredApprovalCount { get; init; }
    public List<SATAxis.Domain.Entities.ApprovalPolicyFlowDefinition> Flows { get; init; } = [];
    public bool RequiresEvidence { get; init; }
    public bool AppliesToGrant { get; init; }
    public bool AppliesToRevoke { get; init; }
    public string MinimumCriticality { get; init; } = string.Empty;
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public string ConnectorType { get; init; } = string.Empty;
    public Guid? ConnectorId { get; init; }
    public string TechnicalAction { get; init; } = string.Empty;
    public Guid? TechnicalRoleId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public string Status { get; init; } = string.Empty;
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public ConnectorDynamicQueryDto? Connector { get; init; }
    public TechnicalRoleDynamicQueryDto? TechnicalRole { get; init; }
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
}
