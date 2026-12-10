namespace SATAxis.Application.DynamicQueries;

public sealed class PersonAgileRoleAssignmentDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid PersonId { get; init; }
    public string? EmployeeNumber { get; init; }
    public string? PersonDisplayName { get; init; }
    public Guid AgileRoleId { get; init; }
    public string? AgileRoleCode { get; init; }
    public string? AgileRoleName { get; init; }
    public string StructureType { get; init; } = string.Empty;
    public Guid? TribeId { get; init; }
    public string? TribeCode { get; init; }
    public string? TribeName { get; init; }
    public Guid? SquadId { get; init; }
    public string? SquadCode { get; init; }
    public string? SquadName { get; init; }
    public Guid? GuildId { get; init; }
    public string? GuildCode { get; init; }
    public string? GuildName { get; init; }
    public Guid? ChapterId { get; init; }
    public string? ChapterCode { get; init; }
    public string? ChapterName { get; init; }
    public string AssignmentMode { get; init; } = string.Empty;
    public DateTimeOffset? StartDate { get; init; }
    public DateTimeOffset? EndDate { get; init; }
    public string Status { get; init; } = string.Empty;
    public Guid? RequestedBySysUserId { get; init; }
    public Guid? ExecutionQueueItemId { get; init; }
    public DateTimeOffset? RemovalRequestedAt { get; init; }
    public DateTimeOffset? RemovalCompletedAt { get; init; }
    public DateTimeOffset? RemovalFailedAt { get; init; }
    public string? RemovalReason { get; init; }
    public string? RemovalFailure { get; init; }
    public int ExpectedTechnicalPermissionCount { get; init; }
    public int DerivedTechnicalPermissionCount { get; init; }
    public int UnexpectedTechnicalPermissionCount { get; init; }
    public int SoDConflictCount { get; init; }
    public PersonDynamicQueryDto? Person { get; init; }
    public AgileRoleDynamicQueryDto? AgileRole { get; init; }
    public AgileTribeDynamicQueryDto? Tribe { get; init; }
    public AgileSquadDynamicQueryDto? Squad { get; init; }
    public AgileGuildDynamicQueryDto? Guild { get; init; }
    public AgileChapterDynamicQueryDto? Chapter { get; init; }
}
