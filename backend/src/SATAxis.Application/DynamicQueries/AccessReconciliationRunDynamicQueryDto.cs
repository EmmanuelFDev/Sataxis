namespace SATAxis.Application.DynamicQueries;

public sealed class AccessReconciliationRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? ConnectorRunId { get; init; }
    public string RunNumber { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public Guid? SecurityMatrixId { get; init; }
    public Guid? SecurityMatrixVersionId { get; init; }
    public int TotalComparedAccesses { get; init; }
    public int MatchingAccesses { get; init; }
    public int NonMatchingAccesses { get; init; }
    public int DeviationCount { get; init; }
    public string Summary { get; init; } = string.Empty;
}
