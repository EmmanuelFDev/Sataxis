using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record GovernedOperationWorkSnapshot(
    ExecutionQueueItem Task,
    GovernedOperationSummaryDto Summary,
    bool HasChildren,
    string ResultVersion,
    string Outcome)
{
    internal string AdministrativeClosureScopeVersion { get; init; } = "";
    internal string AdministrativeClosureBlockReason { get; init; } = "";
    // La recuperación operativa puede seguir abierta después del resultado del intento.
    internal bool NotificationPending { get; init; }
    internal string NotificationOutcome { get; init; } = Outcome;
}
