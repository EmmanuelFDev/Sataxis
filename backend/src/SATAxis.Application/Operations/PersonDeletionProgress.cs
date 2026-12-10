using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PersonDeletionProgress(string Outcome, string Message, long[] PendingAccessTaskIds)
{
    public const string Waiting = "WaitingForPersonDeletionDependencies";

    public static bool IsDependencyWait(string jobType, string? result)
    {
        if (jobType != ExecutionQueueTypes.FormalOrganizationLifecycle) return false;
        try { return JsonSerializer.Deserialize<PersonDeletionProgress>(result ?? "{}")?.Outcome == Waiting; }
        catch (JsonException) { return false; }
    }
}

public sealed record PersonDeletionAccountResult(long[] PendingAccessTaskIds, bool RequiresAttention);

public sealed record PersonDeletionImpact(int Accounts, bool DeactivatesAccounts);
