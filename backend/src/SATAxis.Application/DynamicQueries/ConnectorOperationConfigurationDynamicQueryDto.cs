namespace SATAxis.Application.DynamicQueries;

public sealed class ConnectorOperationConfigurationDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorId { get; init; }
    public string OperationType { get; init; } = string.Empty;
    public string ExecutionMode { get; init; } = string.Empty;
    public string IdempotencyMode { get; init; } = string.Empty;
    public int MaxRetries { get; init; }
    public int TimeoutSeconds { get; init; }
    public string Status { get; init; } = string.Empty;
}
