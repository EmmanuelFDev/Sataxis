namespace SATAxis.Application.DynamicQueries;

public sealed class AgileSquadDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Objective { get; init; }
    public Guid TribeId { get; init; }
    public string? TribeCode { get; init; }
    public string? TribeName { get; init; }
    public Guid? ProductOwnerPersonId { get; init; }
    public string? ProductOwnerDisplayName { get; init; }
    public Guid? TechnicalLeadPersonId { get; init; }
    public string? TechnicalLeadDisplayName { get; init; }
    public Guid? FunctionalOwnerPersonId { get; init; }
    public string? FunctionalOwnerDisplayName { get; init; }
    public DateTimeOffset? StartDate { get; init; }
    public DateTimeOffset? EndDate { get; init; }
    public string Status { get; init; } = string.Empty;
    public AgileTribeDynamicQueryDto? Tribe { get; init; }
    public PersonDynamicQueryDto? ProductOwnerPerson { get; init; }
    public PersonDynamicQueryDto? TechnicalLeadPerson { get; init; }
    public PersonDynamicQueryDto? FunctionalOwnerPerson { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? PersonRoleAssignments { get; init; }
    public IReadOnlyCollection<AgileStructureRoleConfigurationDynamicQueryDto>? RoleConfigurations { get; init; }
}
