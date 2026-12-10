using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class CertificationRelatedOperationSummaryQuery
{
    private static async Task AddRunEventSubjectsAsync(SataxisDbContext db, string ownerType,
        IQueryable<CertificationCampaignRun> runs, List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        var events = from item in db.CertificationCampaignEvents.IgnoreQueryFilters().AsNoTracking()
            join run in runs on item.CertificationCampaignRunId equals run.Id
            where !item.IsDeleted && item.Stage == "EvaluationStarted"
            select new { item.Id, item.DetailsJson, RunId = run.Id, run.CertificationCampaignId, run.RunNumber };
        long cursor = 0; var size = 512;
        while (true)
        {
            using var budget = ReportReadBudget.Begin();
            try
            {
                var window = await events.Where(item => item.Id > cursor).OrderBy(item => item.Id).Take(size).ToArrayAsync(ct);
                if (window.Length == 0) return;
                var links = new List<(long OwnerId, string RunNumber, Guid QueueId)>();
                foreach (var item in window)
                    try
                    {
                        if (JsonSerializer.Deserialize<RunQueueReference>(item.DetailsJson, Json)?.ExecutionQueueItemPublicId is { } id && id != Guid.Empty)
                            links.Add((ownerType == nameof(CertificationCampaign) ? item.CertificationCampaignId : item.RunId, item.RunNumber, id));
                    }
                    catch (JsonException) { }
                var ids = links.Select(link => link.QueueId).Distinct().ToArray();
                var queue = ids.Length == 0 ? [] : await ExecutionQueueDependencyQuery.ReadCommitted(db)
                    .IgnoreQueryFilters().AsNoTracking().Where(item => !item.IsDeleted && ids.Contains(item.PublicId) && item.EntityId.HasValue)
                    .Select(item => new { item.Id, item.PublicId, item.EntityId, item.EntityType }).ToDictionaryAsync(item => item.PublicId, ct);
                var selected = new List<RelatedOperationSubject>(links.Count);
                foreach (var link in links)
                    if (queue.TryGetValue(link.QueueId, out var task))
                        selected.Add(new(link.OwnerId, task.EntityType, task.EntityId!.Value, null, "Ejecución", "Ejecución " + link.RunNumber)
                            { OnlyTaskId = task.Id });
                // Añadir sólo después de completar la ventana permite reintentar sin duplicarla.
                subjects.AddRange(selected);
                cursor = window[^1].Id;
                if (window.Length < size) return;
                if (budget.HasSpareCapacity) size = Math.Min(512, size * 2);
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); }
        }
    }
}
