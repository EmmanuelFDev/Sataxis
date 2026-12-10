namespace SATAxis.Application.DynamicQueries;

public sealed class LaborRoleDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public IReadOnlyCollection<PositionLaborRoleDynamicQueryDto>? PositionLaborRoles { get; init; }
    public IReadOnlyCollection<OrganizationUnitPositionLaborRoleDynamicQueryDto>? OrganizationUnitPositionLaborRoles { get; init; }
    public IReadOnlyCollection<PersonAdditionalLaborRoleAssignmentDynamicQueryDto>? AdditionalLaborRoleAssignments { get; init; }
    public IReadOnlyCollection<LaborRoleTechnicalRoleRequirementDynamicQueryDto>? TechnicalRoleRequirements { get; init; }
    public IReadOnlyCollection<LaborRoleTechnicalPermissionRequirementDynamicQueryDto>? TechnicalPermissionRequirements { get; init; }
}
