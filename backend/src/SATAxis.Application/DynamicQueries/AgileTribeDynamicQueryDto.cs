namespace SATAxis.Application.DynamicQueries;

public sealed class AgileTribeDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public Guid? SponsorOrganizationUnitId { get; init; }
    public string? SponsorOrganizationUnitName { get; init; }
    public Guid? TribeOwnerPersonId { get; init; }
    public string? TribeOwnerDisplayName { get; init; }
    public DateTimeOffset? StartDate { get; init; }
    public DateTimeOffset? EndDate { get; init; }
    public string Status { get; init; } = string.Empty;
    public OrganizationUnitDynamicQueryDto? SponsorOrganizationUnit { get; init; }
    public PersonDynamicQueryDto? TribeOwnerPerson { get; init; }
    public IReadOnlyCollection<AgileSquadDynamicQueryDto>? Squads { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? PersonRoleAssignments { get; init; }
    public IReadOnlyCollection<AgileStructureRoleConfigurationDynamicQueryDto>? RoleConfigurations { get; init; }
    public IReadOnlyCollection<AgileTribeBusinessProcessDynamicQueryDto>? BusinessProcessLinks { get; init; }
}
