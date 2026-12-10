using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record LogicalAccountAutomationResult(string Outcome, string Message, Guid? DeviationId = null, Guid? ApprovalTaskId = null)
{
    public const string WaitingForAccountApplication = "WaitingForAccountApplication";

    // Una espera técnica no acredita que el ejecutor haya terminado su operación.
    public static bool IsDependencyWait(string jobType, string? resultJson)
    {
        if (jobType != ExecutionQueueTypes.ResolveLogicalAccountRequirement) return false;
        try
        {
            return JsonSerializer.Deserialize<LogicalAccountAutomationResult>(resultJson ?? "{}")?.Outcome
                == WaitingForAccountApplication;
        }
        catch (JsonException) { return false; }
    }
}
