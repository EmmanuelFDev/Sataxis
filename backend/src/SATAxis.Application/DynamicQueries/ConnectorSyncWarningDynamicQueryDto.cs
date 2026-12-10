namespace SATAxis.Application.DynamicQueries;

public sealed class ConnectorSyncWarningDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorRunId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string RecordReference { get; init; } = string.Empty;
}
