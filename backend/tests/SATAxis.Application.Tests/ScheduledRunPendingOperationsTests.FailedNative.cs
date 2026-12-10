using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ScheduledRunPendingOperationsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedNativeExecutionRemainsVisibleWhenItsGovernedParentIsNoLongerVisible(bool governedParent)
    {
        await using var db = Database();
        await VerifyFailedNativeAsync(db, governedParent);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqlFailedNativeExecutionSurvivesGovernedParentSuppressionAndHistoryPaging(bool governedParent)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifyFailedNativeAsync(db, governedParent);
    }

    private static async Task VerifyFailedNativeAsync(SataxisDbContext db, bool governedParent)
    {
        var job = new ScheduledJob { Code = "FAILED-NATIVE", Name = "Proceso con ejecución fallida", IsEnabled = false };
        var report = new ReportRun { RunNumber = "FAILED-NATIVE-REPORT", Status = "Completed", Format = "HTML" };
        db.AddRange(job, report); await db.SaveChangesAsync();
        ExecutionQueueItem? proposal = null;
        if (governedParent)
        {
            proposal = new ExecutionQueueItem { EntityType = nameof(ScheduledJob), EntityId = job.Id,
                JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, OperationType = ExecutionOperationTypes.RunManually,
                Status = ExecutionQueueStatuses.Completed, ResultJson = "{\"applied\":true}" };
            db.Add(proposal); await db.SaveChangesAsync();
        }
        var native = await Queue(db, job, ExecutionQueueStatuses.Failed);
        native.ParentExecutionQueueItemId = proposal?.Id;
        native.ErrorMessage = "No se pudo encolar la notificación del reporte.";
        var failedRun = Run(job, new { executionQueueItemPublicId = native.PublicId, reportRunId = report.PublicId });
        failedRun.Status = "Failed";
        failedRun.StartedAt = DateTimeOffset.UtcNow.AddHours(-2);
        db.Add(failedRun);
        db.AddRange(Enumerable.Range(0, 40).Select(index => new ScheduledJobRun { ScheduledJobId = job.Id,
            Status = "Completed", StartedAt = DateTimeOffset.UtcNow.AddMinutes(index), DetailsJson = "{}" }));
        await db.SaveChangesAsync();

        var service = new ScheduledJobService(db, null!);
        var page = (await service.GetRunsAsync(job.PublicId, 1, sortBy: "startedAt", sortDir: "desc"))!;
        Assert.Equal(41, page.Total);
        Assert.DoesNotContain(page.Items, item => item.Id == failedRun.PublicId);
        Assert.All(page.Items, item => Assert.Empty(item.PendingOperations));
        var principal = Assert.Single(await Principal(db, job));
        Assert.Equal(native.PublicId, principal.TaskId);
        Assert.Equal("WorkerTask", principal.TaskKind);
        Assert.Equal(ExecutionQueueStatuses.Failed, principal.Status);
        Assert.True(principal.CanManageFromContext);
        var history = (await service.GetRunsAsync(job.PublicId, 100))!.Items.Single(item => item.Id == failedRun.PublicId);
        Assert.Equal(native.PublicId, Assert.Single(history.PendingOperations).TaskId);

        // Otra ejecución del mismo proceso no sustituye ni duplica el fallo anterior.
        var independent = await Queue(db, job, ExecutionQueueStatuses.Paused);
        db.Add(Run(job, new { executionQueueItemPublicId = independent.PublicId }));
        await db.SaveChangesAsync();
        var simultaneous = await Principal(db, job);
        Assert.Equal(2, simultaneous.Count);
        Assert.Contains(simultaneous, item => item.TaskId == native.PublicId);
        Assert.Contains(simultaneous, item => item.TaskId == independent.PublicId);
        independent.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        Assert.Equal(2, (await Principal(db, job)).Count);
        independent.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        Assert.Equal(native.PublicId, Assert.Single(await Principal(db, job)).TaskId);

        // Cuando el padre vuelve a tener trabajo activo, se conserva una sola entrada resumida.
        native.Status = ExecutionQueueStatuses.Queued; await db.SaveChangesAsync();
        Assert.Equal(proposal?.PublicId ?? native.PublicId, Assert.Single(await Principal(db, job)).TaskId);
        native.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
        Assert.All((await service.GetRunsAsync(job.PublicId, 100))!.Items, item => Assert.Empty(item.PendingOperations));

        // Un aviso fallido no vuelve pendiente un reporte ya terminado.
        db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = native.Id, JobType = ExecutionQueueTypes.Notification,
            EntityType = nameof(ScheduledJobRun), EntityId = failedRun.Id, Status = ExecutionQueueStatuses.Failed });
        await db.SaveChangesAsync();
        Assert.Empty(await Principal(db, job));
    }
}
