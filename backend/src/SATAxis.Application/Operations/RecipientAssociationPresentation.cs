namespace SATAxis.Application.Operations;

// Proyección de lectura. HasRecipient nunca concede autoridad para editar una selección.
public sealed record RecipientAssociationPresentation(
    Guid AccountId, Guid BusinessApplicationId, string ApplicationName,
    Guid ConnectorId, string ConnectorName, bool HasRecipient, string Group,
    int? ExpectedRoleCount, int? ExpectedPermissionCount,
    int? ObservedRoleCount, int? ObservedPermissionCount,
    string ObservationCoverage, DateTimeOffset? LastObservedAt,
    bool? HasFutureNeed, int BlockingTaskCount,
    RecipientRetentionPolicyState Policy, string Reason,
    IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem> Access)
{
    public string AccountName { get; init; } = "";
    public bool HasOtherBlockingOperations { get; init; }
}
