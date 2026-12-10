namespace SATAxis.Application.DynamicQueries;

public sealed class AccountTechnicalPermissionAssignmentDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccountId { get; init; }
    public Guid TechnicalPermissionId { get; init; }
    public string SourceSummary { get; init; } = string.Empty;
    public DateTimeOffset? GrantedAt { get; init; }
    public string DesiredState { get; init; } = string.Empty;
    public string ObservedState { get; init; } = string.Empty;
    public DateTimeOffset? LastObservedAt { get; init; }
    public DateTimeOffset? LastVerifiedAt { get; init; }
    public string EvidenceReference { get; init; } = string.Empty;
    public AccountDynamicQueryDto? Account { get; init; }
    public TechnicalPermissionDynamicQueryDto? TechnicalPermission { get; init; }
    public ApplicationConnectorAccountRecipientDynamicQueryDto? ApplicationConnectorAccountRecipient { get; init; }
}
