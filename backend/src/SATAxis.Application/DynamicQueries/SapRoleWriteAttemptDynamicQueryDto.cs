namespace SATAxis.Application.DynamicQueries;

/// <summary>Consulta del envío SAP; la huella y la evidencia interna no se publican.</summary>
public sealed class SapRoleWriteAttemptDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccessRemediationTaskId { get; init; }
    public string AccountName { get; init; } = string.Empty;
    public string SapClient { get; init; } = string.Empty;
    public DateTimeOffset? ResolvedAt { get; init; }
}
