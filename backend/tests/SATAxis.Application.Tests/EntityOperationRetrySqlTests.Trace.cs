using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class EntityOperationRetrySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TraceFiltersAllPagesAndRetriesFiftyFailuresWithoutTouchingOtherWork()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root) = await SeedAsync(db);
        var rows = Enumerable.Range(0, 160).Select(index => new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id, JobType = "Trabajo QA de trazabilidad",
            Status = index < 50 ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed,
            Attempts = 3, MaxAttempts = 3, FinishedAt = DateTimeOffset.UtcNow,
        }).ToArray();
        var foreign = new ExecutionQueueItem { JobType = rows[0].JobType,
            Status = ExecutionQueueStatuses.Failed, CorrelationId = root.CorrelationId };
        db.AddRange(rows); db.Add(foreign); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var queue = new ExecutionQueueService(db, actor);
        var trace = new ExecutionQueueTraceService(db, queue);
        var selected = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var result = (await trace.GetAsync(root.PublicId, "jobs", page, 20, search: "QA de trazabilidad", status: "Failed"))!;
            Assert.Equal(160, result.Summary.JobCount);
            Assert.Equal(50, result.Relations.Total);
            Assert.Contains("Completed", result.AvailableStatuses);
            Assert.All(result.Relations.Items, row => Assert.True(row.ActionCapabilities!.CanRetry.Allowed));
            selected.AddRange(result.Relations.Items.Select(row => row.Id));
        }
        Assert.Equal(50, selected.Distinct().Count()); Assert.DoesNotContain(foreign.PublicId, selected);
        var readOnly = new ExecutionQueueTraceService(db, new ExecutionQueueService(db, actor with { ReadOnly = true }));
        Assert.All((await readOnly.GetAsync(root.PublicId, "jobs", status: "Failed"))!.Relations.Items,
            row => Assert.False(row.ActionCapabilities!.CanRetry.Allowed));
        var empty = (await trace.GetAsync(root.PublicId, "jobs", page: 9, search: "sin coincidencias", status: "Failed"))!;
        Assert.Empty(empty.Relations.Items); Assert.Equal(0, empty.Relations.Total); Assert.Equal(1, empty.Relations.Page);
        Assert.Equal(50, (await queue.ExecuteBulkActionAsync(new(selected, "retry", "R"))).AffectedCount);
        await using var verified = fixture.CreateContext();
        Assert.Equal(50, await verified.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == root.Id
            && x.Status == ExecutionQueueStatuses.Retry && x.Attempts == 3 && x.MaxAttempts == 4));
        Assert.Equal(110, await verified.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == root.Id
            && x.Status == ExecutionQueueStatuses.Completed));
        Assert.Equal(ExecutionQueueStatuses.Failed, (await verified.ExecutionQueueItems.SingleAsync(x => x.Id == foreign.Id)).Status);
        Assert.Equal(50, (await queue.ExecuteBulkActionAsync(new(selected, "pause", "P"))).AffectedCount);
        Assert.Equal(50, await verified.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == root.Id
            && x.Status == ExecutionQueueStatuses.Paused));
        Assert.Equal(50, (await queue.ExecuteBulkActionAsync(new(selected, "resume", "C"))).AffectedCount);
        Assert.Equal(50, (await queue.ExecuteBulkActionAsync(new(selected, "cancel", "C"))).AffectedCount);
        Assert.Equal(50, await verified.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == root.Id
            && x.Status == ExecutionQueueStatuses.Cancelled));
        Assert.Equal(110, await verified.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == root.Id
            && x.Status == ExecutionQueueStatuses.Completed));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TraceFiltersOperationsAndOriginsAndNamesThePrincipalEntity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root) = await SeedAsync(db);
        var person = new Person { FirstName = "Julián", LastName = "Prueba de traza", EmployeeNumber = "TRACE-NAME" };
        db.Add(person); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "TRACE-FILTER", PersonId = person.Id,
            RemediationType = "GovernedAccountResolveOrLink", Status = AccessRemediationStatuses.Failed };
        db.Add(task); await db.SaveChangesAsync();
        var origin = new ExecutionQueueItem { JobType = "Origen QA identificable", Status = ExecutionQueueStatuses.Failed };
        var namedJob = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed,
            ParentExecutionQueueItemId = root.Id };
        db.AddRange(origin, namedJob); await db.SaveChangesAsync();
        await AccessRemediationTaskOriginRecorder.RecordAsync(db, task, root.Id, default);
        await AccessRemediationTaskOriginRecorder.RecordAsync(db, task, origin.Id, default);
        db.ChangeTracker.Clear();
        var trace = new ExecutionQueueTraceService(db);
        var tasks = (await trace.GetAsync(root.PublicId, "tasks", search: "Julián Prueba", status: "Failed"))!;
        Assert.Equal(task.PublicId, Assert.Single(tasks.Relations.Items).Id);
        Assert.Empty((await trace.GetAsync(root.PublicId, "tasks", search: "Julián", status: "Verified"))!.Relations.Items);
        var origins = (await trace.GetAsync(root.PublicId, "origins", search: "QA identificable", status: "Failed"))!;
        Assert.Equal(origin.PublicId, Assert.Single(origins.Relations.Items).Id);
        Assert.Equal(1, origins.Summary.OriginCount);
        Assert.Contains("Failed", origins.AvailableStatuses);
        var translatedLabel = ExecutionQueueJobTypeOrdering.LabelMap[namedJob.JobType];
        Assert.Equal(namedJob.PublicId, Assert.Single((await trace.GetAsync(root.PublicId, "jobs", search: translatedLabel))!
            .Relations.Items).Id);
        var named = (await new ExecutionQueueService(db, actor).GetAsync(namedJob.PublicId))!;
        Assert.Contains("Julián", named.ChangeContext!.Resource);
        Assert.Contains("Prueba de traza", named.ChangeContext.Resource);
    }
}
