namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientAccessItem(
    Guid AccountId,
    string AccountName,
    Guid BusinessApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    Guid TechnicalPlatformId,
    string TechnicalPlatformName,
    string AccountStatus,
    bool AccountDeletionPending,
    Guid? AccountDeletionTaskId,
    string Status,
    string SelectionSource,
    int PendingTaskCount,
    IReadOnlyList<ApplicationConnectorAccountRecipientConnectorIdentityItem> ConnectorIdentities,
    IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem> Access,
    IReadOnlyList<ApplicationConnectorAccountRecipientRemediationTaskItem> RemediationTasks,
    RecipientRetirementResult? Retirement = null,
    byte[]? RowVersion = null
)
{
    public RecipientAssociationPresentation? Presentation { get; init; }
}
