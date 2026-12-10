namespace SATAxis.Application.DynamicQueries;

public sealed class AccessDeviationDetectionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccessDeviationCaseId { get; init; }
    public Guid AccessDeviationId { get; init; }
    public DateTimeOffset DetectedAt { get; init; }
    public DateTimeOffset EvidenceAt { get; init; }
    public string ComparisonResult { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
}
