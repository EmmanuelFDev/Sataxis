namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalRoleDynamicQueryDto : DynamicPublicEntityDto
{
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public Guid? AccessMechanismId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string MaterializationMode { get; init; } = string.Empty;
    public string DefaultTargetScope { get; init; } = string.Empty;
    public Guid BusinessApplicationId { get; init; }
    public Guid ConnectorId { get; init; }
    public Guid? TechnicalAccessResourceId { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public ConnectorDynamicQueryDto? Connector { get; init; }
    public TechnicalAccessResourceDynamicQueryDto? TechnicalAccessResource { get; init; }
    public IReadOnlyCollection<TechnicalRolePermissionDynamicQueryDto>? PermissionLinks { get; init; }
    public IReadOnlyCollection<TechnicalRoleCompositionDynamicQueryDto>? ReceivingCompositions { get; init; }
    public IReadOnlyCollection<TechnicalRoleCompositionDynamicQueryDto>? ContributingCompositions { get; init; }
    public IReadOnlyCollection<TechnicalRoleOperationDynamicQueryDto>? Operations { get; init; }
    public IReadOnlyCollection<LaborRoleTechnicalRoleRequirementDynamicQueryDto>? LaborRoleRequirements { get; init; }
    public IReadOnlyCollection<AgileStructureRoleTechnicalRoleDynamicQueryDto>? AgileStructureRoleLinks { get; init; }
}
