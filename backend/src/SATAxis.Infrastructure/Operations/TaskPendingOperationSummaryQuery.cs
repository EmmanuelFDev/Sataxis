using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Una solicitud conserva su resumen; sus descendientes no se cuentan como solicitudes nuevas.</summary>
internal static class TaskPendingOperationSummaryQuery
{
    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> ModelAsync(
        SataxisDbContext db, IReadOnlyCollection<long> ids, CancellationToken ct,
        IReadOnlyDictionary<long, ExecutionQueueChildSummaryDto?>? descendants = null)
    {
        var rows = await GovernedOperationSummaryQuery.ForTasksAsync(db, ids, includeTrackedChanges: false, ct);
        return rows.ToDictionary(row => row.Task.Id,
            row => ForPendingColumn(row.Summary, descendants?.GetValueOrDefault(row.Task.Id)));
    }

    private static IReadOnlyList<GovernedOperationSummaryDto> ForPendingColumn(
        GovernedOperationSummaryDto summary, ExecutionQueueChildSummaryDto? descendants)
    {
        var children = summary.ChildSummary;
        if (descendants is { HistoricalFailed: > 0 } && children.Failed > descendants.FailedRequiringAttention)
        {
            if (summary.Status == ExecutionQueueStatuses.Completed && !summary.IsPending
                && descendants is { FailedRequiringAttention: 0, Pending: 0, Running: 0, Paused: 0, Rejected: 0 }
                && children.Active == 0 && children.VerificationPending == 0 && children.Rejected == 0)
                return [];

            summary = summary with { ChildSummary = children with { Failed = descendants.FailedRequiringAttention } };
        }

        return GovernedOperationSummaryFactory.ShouldExpose(summary)
            || summary.AdministrativeClosure is null && summary.OperationalRecovery is null
                && summary.ChildSummary.Failed > 0 ? [summary] : [];
    }
}
