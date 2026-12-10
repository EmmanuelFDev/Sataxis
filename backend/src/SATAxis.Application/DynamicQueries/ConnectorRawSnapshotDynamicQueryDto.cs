namespace SATAxis.Application.DynamicQueries;

public sealed class ConnectorRawSnapshotDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorRunId { get; init; }
    public string SourceType { get; init; } = string.Empty;
    public string Hash { get; init; } = string.Empty;
    public int RecordCount { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
}
