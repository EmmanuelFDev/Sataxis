using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Relaciona una selección gobernada de Cuenta receptora con la incidencia exacta
/// conservada en la fotografía de la propuesta de Cuenta.
/// </summary>
internal static class AccessDeviationRelatedOperationSummaryQuery
{
    private static readonly string[] BlockingStatuses =
    [
        ExecutionQueueStatuses.Paused,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Retry,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Failed
    ];

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db,
        IReadOnlyDictionary<long, Guid> owners,
        CancellationToken ct)
    {
        if (owners.Count == 0)
            return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();

        var candidates = await (
            from task in ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            join snapshot in db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
                on task.Id equals snapshot.ExecutionQueueItemId
            where !task.IsDeleted && task.EntityType == nameof(Account) && task.EntityId.HasValue
                && task.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && BlockingStatuses.Contains(task.Status)
                && !snapshot.IsDeleted && !snapshot.AppliedAt.HasValue
            select new { task.Id, AccountId = task.EntityId.GetValueOrDefault(), snapshot.BeforeJson })
            .ToArrayAsync(ct);

        var ownerIds = owners.Keys.ToHashSet();
        var related = candidates.Select(candidate => new
            {
                candidate.Id,
                candidate.AccountId,
                IncidentId = ReadIncidentId(candidate.BeforeJson)
            })
            .Where(candidate => candidate.IncidentId.HasValue && ownerIds.Contains(candidate.IncidentId.GetValueOrDefault()))
            .ToArray();
        if (related.Length == 0)
            return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();

        var accountIds = related.Select(candidate => candidate.AccountId).Distinct().ToArray();
        var accounts = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(account => accountIds.Contains(account.Id))
            .Select(account => new { account.Id, account.PublicId, account.Username })
            .ToDictionaryAsync(account => account.Id, ct);
        var subjects = related.Where(candidate => accounts.ContainsKey(candidate.AccountId))
            .Select(candidate =>
            {
                var account = accounts[candidate.AccountId];
                return new RelatedOperationSubject(candidate.IncidentId.GetValueOrDefault(), nameof(Account), account.Id,
                    account.PublicId, "Cuenta", $"Cuenta {account.Username}")
                {
                    OnlyTaskId = candidate.Id,
                    CanManageFromContext = true
                };
            })
            .ToArray();
        return await RelatedOperationSummaryQuery.LoadAsync(db, nameof(AccessDeviation), subjects, ct);
    }

    private static long? ReadIncidentId(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("Incident", out var incident)
                && incident.ValueKind == JsonValueKind.Object
                && incident.TryGetProperty("Id", out var id)
                && id.TryGetInt64(out var value)
                    ? value
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
