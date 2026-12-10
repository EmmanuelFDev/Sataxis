namespace SATAxis.Application.DynamicQueries;

public sealed class PersonOrganizationalMovementDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid PersonId { get; init; }
    public Guid SourceAssignmentId { get; init; }
    public Guid TargetAssignmentId { get; init; }
    public Guid? ReturnAssignmentId { get; init; }
    public Guid PreparationQueueItemId { get; init; }
    public DateTimeOffset RequestedStartAt { get; init; }
    public DateTimeOffset? RequestedReturnAt { get; init; }
    public DateTimeOffset? OriginalValidTo { get; init; }
    public string? OriginalClosureReason { get; init; }
    public DateTimeOffset? CancelledAt { get; init; }
    public DateTimeOffset? CompensatedAt { get; init; }
    public string Reason { get; init; } = string.Empty;
}
