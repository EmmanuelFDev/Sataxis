namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueTraceItem(
    Guid Id,
    string Kind,
    string Label,
    string Type,
    string Status,
    string Relationship,
    ExecutionQueueResourceReferenceDto? PersonReference = null,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null,
    DateTimeOffset? ExecutedAt = null
)
{
    public ExecutionQueueActionCapabilitiesDto? ActionCapabilities { get; init; }
    public bool IsHistoricalFailure { get; init; }
}
