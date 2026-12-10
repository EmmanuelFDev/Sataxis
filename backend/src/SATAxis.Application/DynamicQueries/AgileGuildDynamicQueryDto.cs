namespace SATAxis.Application.DynamicQueries;

public sealed class AgileGuildDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public Guid? CommunityLeadPersonId { get; init; }
    public string? CommunityLeadDisplayName { get; init; }
    public string Status { get; init; } = string.Empty;
    public PersonDynamicQueryDto? CommunityLeadPerson { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? PersonRoleAssignments { get; init; }
    public IReadOnlyCollection<AgileStructureRoleConfigurationDynamicQueryDto>? RoleConfigurations { get; init; }
}
