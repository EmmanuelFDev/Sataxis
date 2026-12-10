namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalPermissionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? AccessMechanismId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid BusinessApplicationId { get; init; }
    public Guid ConnectorId { get; init; }
    public Guid TechnicalAccessResourceId { get; init; }
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public ConnectorDynamicQueryDto? Connector { get; init; }
    public TechnicalAccessResourceDynamicQueryDto? TechnicalAccessResource { get; init; }
    public IReadOnlyCollection<TechnicalRolePermissionDynamicQueryDto>? RoleLinks { get; init; }
    public IReadOnlyCollection<TechnicalPermissionOperationDynamicQueryDto>? Operations { get; init; }
    public IReadOnlyCollection<LaborRoleTechnicalPermissionRequirementDynamicQueryDto>? LaborRoleRequirements { get; init; }
    public IReadOnlyCollection<AgileStructureRoleTechnicalPermissionDynamicQueryDto>? AgileStructureRoleLinks { get; init; }
}
