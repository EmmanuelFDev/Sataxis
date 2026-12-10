namespace SATAxis.Application.Operations;

public sealed record AccessRemediationObservationResult(
    Guid AccessRemediationTaskId,
    DateTimeOffset ObservedAt,
    string Status,
    string Message,
    IReadOnlyList<AccessImpactOperationDto> Operations
)
{
    public string Mode { get; init; } = "ObservationOnly";
}
