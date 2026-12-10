namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalRoleOperationDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid TechnicalRoleId { get; init; }
    public string OperationType { get; init; } = string.Empty;
    public string ConfigurationSource { get; init; } = string.Empty;
    public string? ExecutionMode { get; init; }
    public string? TargetScope { get; init; }
    public int? TimeoutSeconds { get; init; }
    public int? MaxRetries { get; init; }
    public string? IdempotencyMode { get; init; }
    public string Status { get; init; } = string.Empty;
    public TechnicalRoleDynamicQueryDto? TechnicalRole { get; init; }
}
