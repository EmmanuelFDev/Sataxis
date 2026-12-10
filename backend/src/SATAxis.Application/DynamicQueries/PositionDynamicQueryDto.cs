namespace SATAxis.Application.DynamicQueries;

public sealed class PositionDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public Guid? ResponsiblePersonId { get; init; }
    public PersonDynamicQueryDto? ResponsiblePerson { get; init; }
    public string Status { get; init; } = string.Empty;
    public IReadOnlyCollection<OrganizationUnitPositionDynamicQueryDto>? OrganizationUnitPositions { get; init; }
    public IReadOnlyCollection<PositionLaborRoleDynamicQueryDto>? PositionLaborRoles { get; init; }
}
