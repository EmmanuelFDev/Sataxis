namespace SATAxis.Application.DynamicQueries;

public sealed class AuditLogDynamicQueryDto : DynamicRelatedEntityDto
{
    public DateTimeOffset Timestamp { get; init; }
    public Guid? SysUserPublicId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string RoleSnapshot { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string TargetEntityType { get; init; } = string.Empty;
    public Guid? TargetEntityPublicId { get; init; }
    public string Result { get; init; } = string.Empty;
    public string IpAddress { get; init; } = string.Empty;
    public string UserAgent { get; init; } = string.Empty;
    public string CorrelationId { get; init; } = string.Empty;
    public string EventCode { get; init; } = string.Empty;
    public string Module { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public string EventType { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string ErrorCode { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string RequestPath { get; init; } = string.Empty;
    public string HttpMethod { get; init; } = string.Empty;
    public string Justification { get; init; } = string.Empty;
    public string? EvidenceReference { get; init; }
}
