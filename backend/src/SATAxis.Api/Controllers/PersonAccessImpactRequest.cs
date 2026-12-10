using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

public sealed record PersonAccessImpactRequest(
    bool Execute = true,
    bool DryRun = false,
    string Reason = "",
    bool Force = false,
    string IdempotencyKey = "",
    string ApplicationScope = AccountAccessSynchronizationSelection.LinkedApplications,
    IReadOnlyCollection<Guid>? AccountIds = null,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null)
{
    public AccessImpactRequest ToCommand() => new(Execute, DryRun, Reason, Force, IdempotencyKey, LogicalAccountDecisions: LogicalAccountDecisions);
}
