namespace SATAxis.Application.Operations;

public sealed record AccessChangeOperationalTotals(
    int Total,
    int InitialScopeImpacts,
    int PendingApproval,
    int ApprovedReady,
    int RunningOrFailed);
