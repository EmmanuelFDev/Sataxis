namespace SATAxis.Application.Operations;

public sealed record AccessDeviationRemediationContext(
    AccessRemediationOperationalRow? Task,
    bool CanStartNewDecision,
    AccessChangeTaskDto? GovernedTask = null,
    IReadOnlyList<GovernedOperationSummaryDto>? GovernedOperations = null);
