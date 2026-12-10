using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationalNoticeService
{
    internal sealed record BusinessScope(bool Pending, string Outcome, bool Warnings, string Cycle, string AccessSummary = "")
    {
        public IReadOnlyList<NotificationMetricGroupDto> Metrics { get; init; } = [];
        public IReadOnlyList<NotificationAccessResolutionDto> Resolutions { get; init; } = [];
    }

    // Los catálogos formales comparten la misma frontera causal de Cuentas y accesos
    // que los tramos de Personas. No reconstruirla sólo desde los hijos de cola.
    internal static async Task<BusinessScope> ReadBusinessScopeAsync(SataxisDbContext db,
        ExecutionQueueItem task, long[] people, CancellationToken ct, long[]? scopeRootIds = null)
    {
        // Un trabajo raíz agregado y ya terminal todavía no posee su Id SQL. No
        // puede tener descendencia persistida; su propio resultado constituye el
        // alcance completo de esta primera publicación.
        if (task.Id <= 0 && task.FinishedAt.HasValue)
        {
            var directOutcome = task.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Rejected or ExecutionQueueStatuses.Cancelled
                ? task.Status
                : ExecutionQueueStatuses.Completed;
            if (!string.IsNullOrWhiteSpace(task.ResultJson))
            {
                try
                {
                    using var result = JsonDocument.Parse(task.ResultJson);
                    if (result.RootElement.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
                    {
                        directOutcome = status.GetString() switch
                        {
                            "Failed" or "Error" => ExecutionQueueStatuses.Failed,
                            "Rejected" => ExecutionQueueStatuses.Rejected,
                            "Cancelled" => ExecutionQueueStatuses.Cancelled,
                            _ => directOutcome
                        };
                    }
                }
                catch (JsonException)
                {
                    // El resultado ilegible se refleja como advertencia, sin inventar
                    // un fallo distinto del estado autoritativo de la cola.
                }
            }
            var directCycle = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(task.PublicId.ToString("D"))));
            return new(false, directOutcome, HasWarnings(task.ResultJson), directCycle);
        }
        await OperationFinalNotice.LockAsync(db, task.PublicId, ct);
        var roots = scopeRootIds ?? [task.Id];
        var dependencies = new List<long>();
        ExecutionQueueItem[] origins = scopeRootIds is null ? [task]
            : await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, roots).AsNoTracking().ToArrayAsync(ct);
        foreach (var origin in origins)
            dependencies.AddRange(await ScheduledLogicalAccountPreparation.NoticeDependenciesAsync(db, origin, ct));
        roots = roots.Concat(dependencies).Distinct().ToArray();
        var descendants = await ReadScopeTasksAsync(db, roots, ct);
        var applications = await ReadAccountApplicationDependenciesAsync(db, people, descendants.Ids, ct);
        if (applications.Length > 0)
        {
            roots = roots.Concat(applications).Distinct().ToArray();
            descendants = await ReadScopeTasksAsync(db, roots, ct);
        }
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, roots, true, ct);
        var shared = await ReadLinkedAccessAsync(db, descendants.Ids, ct);
        var pending = !task.FinishedAt.HasValue || shared.Pending || snapshots.Count == 0
            || snapshots.Any(row => row.NotificationPending)
            || await HasPendingAccountRequirementsAsync(db, descendants.Ids, ct);
        var outcome = shared.Failed || snapshots.Any(row => row.NotificationOutcome == ExecutionQueueStatuses.Failed) ? ExecutionQueueStatuses.Failed
            : shared.Rejected || snapshots.Any(row => row.NotificationOutcome == ExecutionQueueStatuses.Rejected) ? ExecutionQueueStatuses.Rejected
            : shared.Cancelled || snapshots.Any(row => row.NotificationOutcome == ExecutionQueueStatuses.Cancelled) ? ExecutionQueueStatuses.Cancelled
            : ExecutionQueueStatuses.Completed;
        var warnings = descendants.Warnings || shared.Warnings || snapshots.Any(row => HasWarnings(row.Task.ResultJson));
        // El seguimiento conserva el tramo y el ciclo causal, sin fechas ni contadores de reintento.
        var cycle = $"{task.PublicId:D}|{shared.Cycle}";
        var accessSummary = string.Join(" ", new[] { descendants.Summary, shared.ResultSummary }.Where(x => x.Length > 0));
        if (!pending && outcome == ExecutionQueueStatuses.Completed && shared.ResultSummary.Length == 0
            && AllReconciliationsHaveNoAffectedTargets(origins.Select(origin =>
                db.ExecutionQueueItems.Local.FirstOrDefault(local => local.Id == origin.Id)?.ResultJson ?? origin.ResultJson)
                .Concat(descendants.Results)))
            accessSummary += (accessSummary.Length > 0 ? " " : "") + "Sin Cuentas ni accesos que revisar en el alcance de esta operación.";
        return new(pending, outcome, warnings, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cycle))), accessSummary)
        { Metrics = descendants.Metrics.Concat(shared.Metrics).ToArray(), Resolutions = shared.Resolutions };
    }

    internal static bool AllReconciliationsHaveNoAffectedTargets(IEnumerable<string> results)
    {
        var found = false;
        foreach (var json in results)
        {
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                using var result = JsonDocument.Parse(json);
                if (result.RootElement.ValueKind != JsonValueKind.Object) return false;
                if (!result.RootElement.TryGetProperty("reconciliation", out var reconciliation)) continue;
                if (reconciliation.ValueKind != JsonValueKind.Object
                    || !reconciliation.TryGetProperty("Outcome", out var outcome)
                    || outcome.ValueKind != JsonValueKind.String || outcome.GetString() != "NoAffectedTargets") return false;
                found = true;
            }
            catch (JsonException) { return false; }
        }
        return found;
    }
}
