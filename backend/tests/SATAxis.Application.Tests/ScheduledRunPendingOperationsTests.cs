using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Batch;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ScheduledRunPendingOperationsTests
{
    [Fact]
    public async Task HistoryKeepsEachExecutionAndItsReportSeparate()
    {
        await using var db = Database();
        await VerifyScopes(db);
    }

    [Fact]
    public async Task OnlyActualQueueAncestryCollapsesDerivedWork()
    {
        await using var db = Database();
        await VerifyAncestry(db);
    }

    [Fact]
    public async Task DescendantsOfDifferentExecutionsRemainSeparate()
    {
        await using var db = Database();
        await VerifyDistinctDescendants(db);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlHistoryAndJobProjectionPreserveExactOriginsAndPaging()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifyScopes(db);
        await VerifyAncestry(db);
        await VerifyDistinctDescendants(db);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReportExecutionPersistsPublicOriginsOnSuccessAndAfterNotificationFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var job = new ScheduledJob { Code = "CERTIFICATION_EXECUTIVE_SUMMARY", Name = "Resumen", JobType = "Report" };
        db.AddRange(job, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        await db.SaveChangesAsync();
        var processor = new ScheduledJobExecutionProcessor(db, new ReportService(db), null!, null!);
        var queueId = Guid.NewGuid();
        var request = new ScheduledJobExecutionRequest(job.Id, job.Code, "HTML", "{}", false, "", "", 12, "{}", queueId);
        var result = await processor.ExecuteAsync(request);
        Assert.True(result.Success);
        var first = await db.ScheduledJobRuns.SingleAsync();
        var report = await db.ReportRuns.SingleAsync();
        using (var details = JsonDocument.Parse(first.DetailsJson))
        {
            Assert.Equal(queueId, details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
            Assert.Equal(report.PublicId, details.RootElement.GetProperty("reportRunId").GetGuid());
        }
        // La notificación falla después de crear el reporte: su origen no debe perderse al guardar el error.
        await Assert.ThrowsAsync<NullReferenceException>(() => processor.ExecuteAsync(request with { Notify = true }));
        var failed = await db.ScheduledJobRuns.SingleAsync(run => run.Status == "Failed");
        using var failure = JsonDocument.Parse(failed.DetailsJson);
        Assert.Equal(queueId, failure.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
        Assert.Contains(await db.ReportRuns.ToArrayAsync(), item => item.PublicId == failure.RootElement.GetProperty("reportRunId").GetGuid());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RealReportProducerKeepsDistinctOriginsAndDoesNotTurnNotificationFailuresIntoPendingModelChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var job = new ScheduledJob { Code = "CERTIFICATION_EXECUTIVE_SUMMARY", Name = "Resumen", JobType = "Report" };
        db.AddRange(job, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var processor = new ScheduledJobExecutionProcessor(db, new ReportService(db),
            new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser()), null!);
        var parents = new List<ExecutionQueueItem>();
        foreach (var index in Enumerable.Range(0, 2))
        {
            var parent = await Queue(db, job, ExecutionQueueStatuses.Completed);
            parents.Add(parent);
            var request = new ScheduledJobExecutionRequest(job.Id, job.Code, "HTML", "{}", true,
                "Email", "prueba@example.test", parent.Id, "{}", parent.PublicId);
            Assert.True((await processor.ExecuteAsync(request)).Success);
        }
        var children = await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.Notification)
            .OrderBy(item => item.Id).ToArrayAsync();
        Assert.Equal(2, children.Length);
        Assert.Equal(2, await db.ReportRuns.CountAsync());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.JobType == ExecutionQueueTypes.ReportGeneration));
        for (var index = 0; index < 2; index++)
        {
            Assert.Equal(parents[index].Id, children[index].ParentExecutionQueueItemId);
            children[index].Status = ExecutionQueueStatuses.Paused;
        }
        await db.SaveChangesAsync();
        var service = new ScheduledJobService(db, null!);
        async Task AssertHistory()
        {
            // Las notificaciones no forman parte del trabajo de modelo/acceso pendiente.
            Assert.Empty(await Principal(db, job));
            var reportIds = new HashSet<Guid>();
            foreach (var run in (await service.GetRunsAsync(job.PublicId, 20))!.Items)
            {
                var stored = await db.ScheduledJobRuns.SingleAsync(item => item.PublicId == run.Id);
                using var details = JsonDocument.Parse(stored.DetailsJson);
                var rootId = details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid();
                Assert.True(reportIds.Add(details.RootElement.GetProperty("reportRunId").GetGuid()));
                var parent = parents.Single(item => item.PublicId == rootId);
                var child = children.Single(item => item.ParentExecutionQueueItemId == parent.Id);
                Assert.Equal(nameof(ScheduledJobRun), child.EntityType);
                Assert.Equal(stored.Id, child.EntityId);
                Assert.Empty(run.PendingOperations);
            }
            Assert.Equal(2, reportIds.Count);
        }
        await AssertHistory();
        children[0].Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        await AssertHistory();
        children[0].Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        await AssertHistory();
        children[1].Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        await AssertHistory();
    }

    private static async Task VerifyScopes(SataxisDbContext db)
    {
        var job = new ScheduledJob { Code = "SCOPED", Name = "Proceso", NextRunAt = DateTimeOffset.UtcNow.AddDays(1) };
        var other = new ScheduledJob { Code = "FOREIGN", Name = "Otro proceso" };
        var report = new ReportRun { RunNumber = "SCOPED-REPORT", Format = "HTML", Status = "Completed" };
        db.AddRange(job, other, report); await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
        var firstQueue = await Queue(db, job, ExecutionQueueStatuses.Completed);
        var secondQueue = await Queue(db, job, ExecutionQueueStatuses.Paused);
        var foreignQueue = await Queue(db, other, ExecutionQueueStatuses.Running);
        var reportQueue = new ExecutionQueueItem { EntityType = nameof(ReportRun), EntityId = report.Id,
            JobType = ExecutionQueueTypes.ReportGeneration, Status = ExecutionQueueStatuses.Queued };
        db.Add(reportQueue); await db.SaveChangesAsync();
        var first = Run(job, new { executionQueueItemPublicId = firstQueue.PublicId, reportRunId = report.PublicId });
        var second = Run(job, new { executionQueueItemPublicId = secondQueue.PublicId });
        var malformed = Run(job, new { }); malformed.DetailsJson = "{inválido";
        var missing = Run(job, new { reportRunId = Guid.NewGuid() });
        var foreign = Run(job, new { executionQueueItemPublicId = foreignQueue.PublicId });
        var wrongGuid = Run(job, new { executionQueueItemPublicId = "no-es-un-guid" });
        var array = Run(job, new { }); array.DetailsJson = "[]";
        db.AddRange(first, second, malformed, missing, foreign, wrongGuid, array);
        await db.SaveChangesAsync();
        var service = new ScheduledJobService(db, null!);
        var history = (await service.GetRunsAsync(job.PublicId, 200))!;
        Assert.Equal(7, history.Total);
        Assert.Equal(reportQueue.PublicId, Assert.Single(history.Items.Single(run => run.Id == first.PublicId).PendingOperations).TaskId);
        Assert.Equal(secondQueue.PublicId, Assert.Single(history.Items.Single(run => run.Id == second.PublicId).PendingOperations).TaskId);
        Assert.All(history.Items.Where(run => run.Id != first.PublicId && run.Id != second.PublicId), run => Assert.Empty(run.PendingOperations));
        var principal = await Principal(db, job);
        Assert.Equal(2, principal.Count);
        Assert.DoesNotContain(principal, task => task.TaskId == foreignQueue.PublicId);
        Assert.All(principal, task => Assert.Equal("WorkerTask", task.TaskKind));
        var page = (await service.GetRunsAsync(job.PublicId, 1, page: 2, sortBy: "startedAt", sortDir: "asc"))!;
        Assert.Equal(7, page.Total); Assert.Equal(2, page.Page); Assert.Single(page.Items);
        if (db.Database.IsSqlServer())
        {
            var resultPage = (await service.GetRunsAsync(job.PublicId, 1, page: 2, sortBy: "result", sortDir: "asc"))!;
            Assert.Equal(7, resultPage.Total); Assert.Single(resultPage.Items);
        }
        // El pendiente no debe depender de que su ejecución esté en la primera página del historial.
        db.AddRange(Enumerable.Range(0, 30).Select(index => new ScheduledJobRun { ScheduledJobId = job.Id,
            Status = "Completed", StartedAt = DateTimeOffset.UtcNow.AddMinutes(index + 1), DetailsJson = "{}" }));
        await db.SaveChangesAsync();
        Assert.All((await service.GetRunsAsync(job.PublicId, 20))!.Items, run => Assert.Empty(run.PendingOperations));
        Assert.Equal(2, (await Principal(db, job)).Count);
        reportQueue.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        Assert.Contains(await Principal(db, job), task => task.TaskId == reportQueue.PublicId && task.Status == ExecutionQueueStatuses.Failed);
        history = (await service.GetRunsAsync(job.PublicId, 200))!;
        Assert.Equal("WorkerTask", Assert.Single(history.Items.Single(run => run.Id == first.PublicId).PendingOperations).TaskKind);
        reportQueue.Status = ExecutionQueueStatuses.Completed; secondQueue.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
        Assert.All((await service.GetRunsAsync(job.PublicId, 200))!.Items, run => Assert.Empty(run.PendingOperations));
        firstQueue.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        Assert.Equal(firstQueue.PublicId, Assert.Single(await Principal(db, job)).TaskId);
        firstQueue.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
    }

    private static async Task VerifyAncestry(SataxisDbContext db)
    {
        var job = new ScheduledJob { Code = "ANCESTRY", Name = "Origen real" };
        var report = new ReportRun { RunNumber = "ANCESTRY-REPORT", Format = "HTML" };
        db.AddRange(job, report); await db.SaveChangesAsync();
        var parent = await Queue(db, job, ExecutionQueueStatuses.Completed);
        var child = new ExecutionQueueItem { ParentExecutionQueueItemId = parent.Id, EntityType = nameof(ReportRun), EntityId = report.Id,
            JobType = ExecutionQueueTypes.ReportGeneration, Status = ExecutionQueueStatuses.Queued };
        db.Add(child);
        db.Add(Run(job, new { executionQueueItemPublicId = parent.PublicId, reportRunId = report.PublicId }));
        await db.SaveChangesAsync();
        var service = new ScheduledJobService(db, null!);
        var pending = Assert.Single(Assert.Single((await service.GetRunsAsync(job.PublicId, 20))!.Items).PendingOperations);
        Assert.Equal(parent.PublicId, pending.TaskId);
        Assert.Equal("DerivedWorkRunning", pending.PresentationState); Assert.Equal(1, pending.ChildSummary.Active);
        Assert.Single(await Principal(db, job));
        child.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        Assert.Equal("RequiresAttention", Assert.Single(await Principal(db, job)).PresentationState);
        child.ParentExecutionQueueItemId = null; parent.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(2, Assert.Single((await service.GetRunsAsync(job.PublicId, 20))!.Items).PendingOperations.Count);
        var proposal = new ExecutionQueueItem { EntityType = nameof(ScheduledJob), EntityId = job.Id,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Completed, ResultJson = "{\"applied\":true}" };
        db.Add(proposal); await db.SaveChangesAsync();
        parent.ParentExecutionQueueItemId = proposal.Id; await db.SaveChangesAsync();
        // La solicitud gobernada y su ejecución no son dos pendientes del proceso. El reporte independiente sí.
        var principal = await Principal(db, job);
        Assert.Equal(2, principal.Count);
        Assert.Contains(principal, task => task.TaskId == proposal.PublicId);
        Assert.DoesNotContain(principal, task => task.TaskId == parent.PublicId);
        Assert.Equal(2, Assert.Single((await service.GetRunsAsync(job.PublicId, 20))!.Items).PendingOperations.Count);
        child.Status = ExecutionQueueStatuses.Completed; parent.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
    }

    // Contrato de proyección de referencias persistidas; no representa un productor vivo de ReportGeneration.
    private static async Task VerifyDistinctDescendants(SataxisDbContext db)
    {
        var job = new ScheduledJob { Code = "DISTINCT-DESCENDANTS", Name = "Dos ejecuciones" };
        db.Add(job); await db.SaveChangesAsync();
        var roots = new List<ExecutionQueueItem>();
        var children = new List<ExecutionQueueItem>();
        foreach (var index in Enumerable.Range(0, 2))
        {
            var report = new ReportRun { RunNumber = "DISTINCT-" + index, Format = "HTML" };
            db.Add(report); await db.SaveChangesAsync();
            var parent = await Queue(db, job, ExecutionQueueStatuses.Completed);
            roots.Add(parent);
            var child = new ExecutionQueueItem { ParentExecutionQueueItemId = parent.Id, EntityType = nameof(ReportRun), EntityId = report.Id,
                JobType = ExecutionQueueTypes.ReportGeneration, Status = ExecutionQueueStatuses.Queued };
            children.Add(child); db.Add(child);
            db.Add(Run(job, new { executionQueueItemPublicId = parent.PublicId, reportRunId = report.PublicId }));
        }
        await db.SaveChangesAsync();
        var service = new ScheduledJobService(db, null!);
        var principal = await Principal(db, job);
        Assert.Equal(2, principal.Count);
        Assert.All(roots, root => Assert.Contains(principal, item => item.TaskId == root.PublicId));
        async Task AssertRows()
        {
            foreach (var row in (await service.GetRunsAsync(job.PublicId, 20))!.Items)
            {
                var stored = await db.ScheduledJobRuns.SingleAsync(item => item.PublicId == row.Id);
                using var origin = JsonDocument.Parse(stored.DetailsJson);
                var rootId = origin.RootElement.GetProperty("executionQueueItemPublicId").GetGuid();
                var root = roots.Single(item => item.PublicId == rootId);
                var child = children.Single(item => item.ParentExecutionQueueItemId == root.Id);
                if (child.Status == ExecutionQueueStatuses.Completed) Assert.Empty(row.PendingOperations);
                else
                {
                    var pending = Assert.Single(row.PendingOperations);
                    Assert.Equal(rootId, pending.TaskId);
                    Assert.Equal(child.Status == ExecutionQueueStatuses.Failed ? "RequiresAttention" : "DerivedWorkRunning", pending.PresentationState);
                    Assert.Equal(1, pending.ChildSummary.Total);
                }
            }
        }
        await AssertRows();
        children[0].Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        await AssertRows(); Assert.Equal(2, (await Principal(db, job)).Count);
        children[0].Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        await AssertRows(); Assert.Equal(roots[1].PublicId, Assert.Single(await Principal(db, job)).TaskId);
        children[1].Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        await AssertRows(); Assert.Empty(await Principal(db, job));
    }

    private static ScheduledJobRun Run(ScheduledJob job, object origin) => new()
    { ScheduledJobId = job.Id, Status = "Completed", DetailsJson = JsonSerializer.Serialize(origin) };
    private static async Task<ExecutionQueueItem> Queue(SataxisDbContext db, ScheduledJob job, string status)
    {
        var queue = new ExecutionQueueItem { EntityType = nameof(ScheduledJob), EntityId = job.Id, JobType = ExecutionQueueTypes.ScheduledJob, Status = status };
        db.Add(queue); await db.SaveChangesAsync(); return queue;
    }
    private static async Task<IReadOnlyList<GovernedOperationSummaryDto>> Principal(SataxisDbContext db, ScheduledJob job) =>
        (await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<ScheduledJob>(db, nameof(ScheduledJob), [job.PublicId]))
            .SingleOrDefault()?.PendingOperations ?? [];
    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
