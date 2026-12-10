namespace SATAxis.Application.DynamicQueries;

public sealed class SecurityMatrixVersionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid SecurityMatrixId { get; init; }
    public int VersionNumber { get; init; }
    public string Status { get; init; } = string.Empty;
    public Guid? CreatedFromVersionId { get; init; }
    public Guid? SubmittedBySysUserId { get; init; }
    public DateTimeOffset? SubmittedAt { get; init; }
    public Guid? ApprovedBySysUserId { get; init; }
    public DateTimeOffset? ApprovedAt { get; init; }
    public Guid? PublishedBySysUserId { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public string ChangeSummary { get; init; } = string.Empty;
    public int RowCount { get; init; }
    public string Hash { get; init; } = string.Empty;
    public SecurityMatrixVersionDynamicQueryDto? CreatedFromVersion { get; init; }
    public IReadOnlyCollection<SecurityMatrixVersionDynamicQueryDto>? DerivedVersions { get; init; }
    public SecurityMatrixDynamicQueryDto? SecurityMatrix { get; init; }
}
