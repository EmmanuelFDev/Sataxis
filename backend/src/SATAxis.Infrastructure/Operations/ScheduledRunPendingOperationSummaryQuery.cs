using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Origen persistido de cada ejecución; no relaciona trabajos por fecha, nombre ni próxima ocurrencia.</summary>
internal static class ScheduledRunPendingOperationSummaryQuery
{
    private sealed record Origin(Guid? ExecutionQueueItemPublicId, Guid? ReportRunId);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] PendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, IReadOnlyCollection<ScheduledJobRun> runs, CancellationToken ct, bool groupByJob = false)
    {
        var origins = new Dictionary<long, Origin>();
        foreach (var run in runs)
            try
            {
                if (JsonSerializer.Deserialize<Origin>(run.DetailsJson, Json) is { } origin) origins[run.Id] = origin;
            }
            catch (JsonException) { }
        if (origins.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var queueIds = origins.Values.Where(origin => origin.ExecutionQueueItemPublicId.HasValue)
            .Select(origin => origin.ExecutionQueueItemPublicId!.Value).ToArray();
        var reportIds = origins.Values.Where(origin => origin.ReportRunId.HasValue).Select(origin => origin.ReportRunId!.Value).ToArray();
        var jobIds = runs.Select(run => run.ScheduledJobId).Distinct().ToArray();
        var jobs = await db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().Where(job => jobIds.Contains(job.Id))
            .Select(job => new { job.Id, job.PublicId, job.Name }).ToDictionaryAsync(job => job.Id, ct);
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => !task.IsDeleted && queueIds.Contains(task.PublicId) && task.JobType == ExecutionQueueTypes.ScheduledJob
                && task.EntityType == nameof(ScheduledJob) && task.EntityId.HasValue && jobIds.Contains(task.EntityId.Value))
            .Select(task => new { task.Id, task.PublicId, task.EntityId }).ToDictionaryAsync(task => task.PublicId, ct);
        var reports = await db.ReportRuns.IgnoreQueryFilters().AsNoTracking().Where(report => reportIds.Contains(report.PublicId))
            .Select(report => new { report.Id, report.PublicId, report.RunNumber }).ToDictionaryAsync(report => report.PublicId, ct);
        var subjects = new List<RelatedOperationSubject>();
        if (groupByJob)
            subjects.AddRange(jobs.Values.Select(job => new RelatedOperationSubject(job.Id, nameof(ScheduledJob), job.Id,
                job.PublicId, "Proceso", "Proceso " + job.Name)));
        foreach (var run in runs)
        {
            if (!origins.TryGetValue(run.Id, out var origin)) continue;
            var ownerId = groupByJob ? run.ScheduledJobId : run.Id;
            if (origin.ExecutionQueueItemPublicId.HasValue && queue.TryGetValue(origin.ExecutionQueueItemPublicId.Value, out var task)
                && task.EntityId == run.ScheduledJobId && jobs.TryGetValue(run.ScheduledJobId, out var job))
                subjects.Add(new(ownerId, nameof(ScheduledJob), job.Id, job.PublicId, "Proceso", "Proceso " + job.Name) { OnlyTaskId = task.Id });
            if (origin.ReportRunId.HasValue && reports.TryGetValue(origin.ReportRunId.Value, out var report))
                subjects.Add(new(ownerId, nameof(ReportRun), report.Id, report.PublicId, "Reporte", "Reporte " + report.RunNumber));
        }
        return await RelatedOperationSummaryQuery.LoadAsync(db, groupByJob ? nameof(ScheduledJob) : nameof(ScheduledJobRun), subjects, ct,
            includeOperationalJobs: true, includeFailedOperationalJobs: true);
    }

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> ForJobsAsync(
        SataxisDbContext db, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        if (owners.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var runs = await PendingRuns(db, owners.Keys.ToArray()).IgnoreQueryFilters().AsNoTracking().ToArrayAsync(ct);
        return await LoadAsync(db, runs, ct, groupByJob: true);
    }

    private static IQueryable<ScheduledJobRun> PendingRuns(SataxisDbContext db, long[] jobIds)
    {
        if (!db.Database.IsSqlServer()) return db.ScheduledJobRuns.Where(run => !run.IsDeleted && jobIds.Contains(run.ScheduledJobId));
        var ids = JsonSerializer.Serialize(jobIds);
        var statuses = JsonSerializer.Serialize(PendingStatuses);
        var empty = "{}";
        return db.ScheduledJobRuns.FromSqlInterpolated($$"""
            SELECT run.* FROM [sataxis].[ScheduledJobRun] run
            OUTER APPLY OPENJSON(CASE WHEN ISJSON(run.DetailsJson)=1 AND LEFT(LTRIM(run.DetailsJson),1)=N'{' THEN run.DetailsJson ELSE {{empty}} END)
                WITH (QueueId nvarchar(100) '$.executionQueueItemPublicId',ReportId nvarchar(100) '$.reportRunId') origin
            WHERE run.IsDeleted=0 AND run.ScheduledJobId IN (SELECT value FROM OPENJSON({{ids}}) WITH (value bigint '$'))
              AND (
                EXISTS (SELECT 1 FROM [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED)
                    WHERE q.IsDeleted=0 AND q.PublicId=TRY_CONVERT(uniqueidentifier,origin.QueueId)
                      AND q.EntityType=N'ScheduledJob' AND q.EntityId=run.ScheduledJobId AND q.JobType=N'ScheduledJob'
                      AND q.Status IN (SELECT value FROM OPENJSON({{statuses}}) WITH (value nvarchar(40) '$')))
                OR EXISTS (SELECT 1 FROM [sataxis].[ReportRun] report
                    JOIN [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED) ON q.EntityId=report.Id
                        AND q.EntityType=N'ReportRun' AND q.JobType=N'ReportGeneration'
                    WHERE report.PublicId=TRY_CONVERT(uniqueidentifier,origin.ReportId) AND q.IsDeleted=0
                      AND q.Status IN (SELECT value FROM OPENJSON({{statuses}}) WITH (value nvarchar(40) '$')))
              )
            """);
    }
}
