namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalPermissionOperationDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid TechnicalPermissionId { get; init; }
    public string OperationType { get; init; } = string.Empty;
    public string ExecutionMode { get; init; } = string.Empty;
    public int? TimeoutSeconds { get; init; }
    public int? MaxRetries { get; init; }
    public string? IdempotencyMode { get; init; }
    public string Status { get; init; } = string.Empty;
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
}
