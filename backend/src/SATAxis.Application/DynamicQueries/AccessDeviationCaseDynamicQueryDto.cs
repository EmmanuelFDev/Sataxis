namespace SATAxis.Application.DynamicQueries;

public sealed class AccessDeviationCaseDynamicQueryDto : DynamicPublicEntityDto
{
    public string CaseNumber { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string ComparisonResult { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public DateTimeOffset? DueDate { get; init; }
    public string ResolutionNotes { get; init; } = string.Empty;
    public DateTimeOffset FirstDetectedAt { get; init; }
    public DateTimeOffset LastDetectedAt { get; init; }
    public DateTimeOffset LastEvidenceAt { get; init; }
    public DateTimeOffset? ResolvedAt { get; init; }
    public int DetectionCount { get; init; }
}
