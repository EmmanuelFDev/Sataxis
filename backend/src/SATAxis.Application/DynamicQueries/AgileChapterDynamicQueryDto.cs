namespace SATAxis.Application.DynamicQueries;

public sealed class AgileChapterDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public Guid? ChapterLeadPersonId { get; init; }
    public string? ChapterLeadDisplayName { get; init; }
    public string Status { get; init; } = string.Empty;
    public PersonDynamicQueryDto? ChapterLeadPerson { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? PersonRoleAssignments { get; init; }
    public IReadOnlyCollection<AgileStructureRoleConfigurationDynamicQueryDto>? RoleConfigurations { get; init; }
}
