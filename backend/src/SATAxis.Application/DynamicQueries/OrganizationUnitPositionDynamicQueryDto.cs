namespace SATAxis.Application.DynamicQueries;

public sealed class OrganizationUnitPositionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid OrganizationUnitId { get; init; }
    public Guid PositionId { get; init; }
    public OrganizationUnitDynamicQueryDto? OrganizationUnit { get; init; }
    public PositionDynamicQueryDto? Position { get; init; }
    public IReadOnlyCollection<PersonOrganizationalAssignmentDynamicQueryDto>? PersonOrganizationalAssignments { get; init; }
    public IReadOnlyCollection<OrganizationUnitPositionLaborRoleDynamicQueryDto>? LaborRoleAssignments { get; init; }
}
