using SATAxis.Application.Operations;

namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessTableItem(
    TechnicalAccessCatalogItem Access,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    Guid? ModelChangeTaskId)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = GovernedOperations;
}
