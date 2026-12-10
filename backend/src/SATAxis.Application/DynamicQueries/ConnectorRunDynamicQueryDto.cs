namespace SATAxis.Application.DynamicQueries;

public sealed class ConnectorRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid ConnectorId { get; init; }
    public string RunNumber { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string TriggeredBy { get; init; } = string.Empty;
    public bool DryRun { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public int RecordsRead { get; init; }
    public int RecordsNormalized { get; init; }
    public int ErrorCount { get; init; }
    public int WarningCount { get; init; }
    public string Summary { get; init; } = string.Empty;
}
