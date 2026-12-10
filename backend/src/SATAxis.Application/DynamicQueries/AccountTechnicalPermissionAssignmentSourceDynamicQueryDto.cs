namespace SATAxis.Application.DynamicQueries;

public sealed class AccountTechnicalPermissionAssignmentSourceDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AccountTechnicalPermissionAssignmentId { get; init; }
    public Guid? RequestedTechnicalRoleId { get; init; }
    public string SourceType { get; init; } = string.Empty;
    public string SourceName { get; init; } = string.Empty;
    public string SourceReference { get; init; } = string.Empty;
    public string SourceCategory { get; init; } = string.Empty;
    public string SourceRouteKey { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string EvidenceReference { get; init; } = string.Empty;
    public string ResolutionFingerprint { get; init; } = string.Empty;
    public Guid? CorrelationId { get; init; }
    public DateTimeOffset ValidFrom { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public DateTimeOffset? ClosedAt { get; init; }
    public string ClosureReason { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}
