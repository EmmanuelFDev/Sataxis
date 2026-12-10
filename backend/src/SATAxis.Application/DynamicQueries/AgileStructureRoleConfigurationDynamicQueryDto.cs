namespace SATAxis.Application.DynamicQueries;

public sealed class AgileStructureRoleConfigurationDynamicQueryDto : DynamicPublicEntityDto
{
    public string StructureType { get; init; } = string.Empty;
    public Guid AgileRoleId { get; init; }
    public Guid? TribeId { get; init; }
    public Guid? SquadId { get; init; }
    public Guid? GuildId { get; init; }
    public Guid? ChapterId { get; init; }
    public Guid? ExecutionQueueItemId { get; init; }
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string Status { get; init; } = string.Empty;
    public AgileRoleDynamicQueryDto? AgileRole { get; init; }
    public AgileTribeDynamicQueryDto? Tribe { get; init; }
    public AgileSquadDynamicQueryDto? Squad { get; init; }
    public AgileGuildDynamicQueryDto? Guild { get; init; }
    public AgileChapterDynamicQueryDto? Chapter { get; init; }
    public IReadOnlyCollection<AgileStructureRoleTechnicalRoleDynamicQueryDto>? TechnicalRoleLinks { get; init; }
    public IReadOnlyCollection<AgileStructureRoleTechnicalPermissionDynamicQueryDto>? TechnicalPermissionLinks { get; init; }
}
