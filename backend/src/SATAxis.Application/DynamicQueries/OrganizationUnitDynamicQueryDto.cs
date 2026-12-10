namespace SATAxis.Application.DynamicQueries;

public sealed class OrganizationUnitDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid OrganizationUnitTypeId { get; init; }
    public Guid? ParentOrganizationUnitId { get; init; }
    public Guid? CompanyId { get; init; }
    public Guid? ResponsiblePersonId { get; init; }
    public string Status { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public OrganizationUnitTypeDynamicQueryDto? OrganizationUnitType { get; init; }
    public OrganizationUnitDynamicQueryDto? ParentOrganizationUnit { get; init; }
    public IReadOnlyCollection<OrganizationUnitDynamicQueryDto>? ChildOrganizationUnits { get; init; }
    public CompanyDynamicQueryDto? Company { get; init; }
    public PersonDynamicQueryDto? ResponsiblePerson { get; init; }
    public IReadOnlyCollection<OrganizationUnitPositionDynamicQueryDto>? OrganizationUnitPositions { get; init; }
}
