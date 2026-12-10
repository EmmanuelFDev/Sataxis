namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryObservationPage(IReadOnlyList<AccountDiscoveryObservationView> Items, int Total, int Page, int PageSize);
