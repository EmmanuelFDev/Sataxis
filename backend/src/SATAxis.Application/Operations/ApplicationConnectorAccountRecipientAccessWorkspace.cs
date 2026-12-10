namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientAccessWorkspace(
    Guid PersonId,
    DateTimeOffset EffectiveAt,
    IReadOnlyList<ApplicationConnectorAccountRecipientAccessItem> Items,
    IReadOnlyList<ApplicationConnectorAccountRecipientExpectedAccessItem> ExpectedAccess,
    bool AllowAccountReuseOnReplication,
    ApplicationConnectorAccountRecipientSynchronizationRequestResult? Synchronization = null,
    RecipientRetirementResult? Retirement = null,
    bool DefaultMainAccountOnCreate = false,
    IReadOnlyList<GovernedOperationSummaryDto>? CreationOperations = null,
    IReadOnlyList<AccountRecipientPreparationTarget>? PreparationTargets = null
)
{
    public IReadOnlyList<RecipientAssociationPresentation> Associations { get; init; } = [];
    public bool ExpectedCalculationAvailable { get; init; } = true;
}
