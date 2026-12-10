namespace SATAxis.Application.DynamicQueries;

public sealed class WorkerNodeDynamicQueryDto : DynamicRelatedEntityDto
{
    public string WorkerName { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string ServiceVersion { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset LastHeartbeatAt { get; init; }
    public int ConfiguredThreads { get; init; }
    public int ActiveThreads { get; init; }
    public long ConfigVersion { get; init; }
}
