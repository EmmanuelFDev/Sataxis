namespace SATAxis.Application.Operations;

public sealed record AccountViewDetailResponse(
    AccountGovernedDetailStateDto Detail,
    bool HasPerson,
    IReadOnlyList<AccountViewConnectorGroup> Groups,
    IReadOnlyList<ApplicationConnectorAccountRecipientAccessItem> Items
)
{
    public IReadOnlyList<RecipientAssociationPresentation> Associations { get; init; } = [];
    public bool? ExpectedCalculationAvailable { get; init; }
}
