using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

public sealed record AgileAssignmentAccessImpactRequest(
    bool Execute = true,
    bool DryRun = false,
    string Reason = "",
    bool Force = false,
    string IdempotencyKey = "")
{
    public AccessImpactRequest ToCommand() => new(Execute, DryRun, Reason, Force, IdempotencyKey);
}
