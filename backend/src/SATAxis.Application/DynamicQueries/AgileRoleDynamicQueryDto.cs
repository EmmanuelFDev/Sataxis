namespace SATAxis.Application.DynamicQueries;

public sealed class AgileRoleDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public IReadOnlyCollection<PersonAgileRoleAssignmentDynamicQueryDto>? PersonAssignments { get; init; }
    public IReadOnlyCollection<AgileStructureRoleConfigurationDynamicQueryDto>? StructureConfigurations { get; init; }
}
