using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationBatchRemediationResult(
    Guid RunId,
    int TotalTasks,
    int Executed,
    int DryRuns,
    int PendingApproval,
    int Failed,
    string Message
)
{
    public int Queued { get; init; }
    public int PendingReason { get; init; }
}
