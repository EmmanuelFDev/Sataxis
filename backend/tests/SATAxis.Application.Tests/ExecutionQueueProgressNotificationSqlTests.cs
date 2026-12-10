using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueProgressNotificationSqlTests
{
    [Fact]
    public async Task OwnedProgressAndCompletionPublishAtomicallyAtEveryDiagnosticLevel()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var setup = fixture.CreateContext())
        {
            setup.SystemParameters.Add(new SystemParameter { Key = "ExecutionQueueItemLogLevel", Value = "Information" });
            await setup.SaveChangesAsync();
        }
        foreach (var level in new[] { "Information", "Debug", "Warning", "Error", "Critical", "None" })
        {
            long jobId;
            long cursor;
            await using (var db = fixture.CreateContext())
            {
                var parameter = await db.SystemParameters.SingleAsync(parameter => parameter.Key == "ExecutionQueueItemLogLevel");
                parameter.Value = level;
                var job = new ExecutionQueueItem
                {
                    QueueName = "certification", JobType = CertificationCampaignQueueJobTypes.Execute,
                    Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "certification-progress-test",
                    LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1, MaxAttempts = 1
                };
                db.ExecutionQueueItems.Add(job);
                await db.SaveChangesAsync();
                jobId = job.Id;
                cursor = (await new ExecutionQueueService(db).RealtimeChangesAsync(null)).Cursor;
                await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => new ExecutionQueueService(db)
                    .UpdateOwnedProgressByInternalIdAsync(jobId, "otro-worker", TimeSpan.FromMinutes(10),
                        new UpdateExecutionQueueProgressRequest(99, 99, 100, "Avance sin autoridad")));
                Assert.Equal(0, await db.ExecutionQueueItemLogs.CountAsync(log => log.ExecutionQueueItemId == jobId));
                await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(jobId,
                    "certification-progress-test", TimeSpan.FromMinutes(10),
                    new UpdateExecutionQueueProgressRequest(47, 50, 100, "Evaluando accesos"));
            }
            // Otra conexión sólo puede ver el progreso junto con su notificación confirmada.
            await using (var read = fixture.CreateContext())
            {
                var service = new ExecutionQueueService(read);
                var progress = await service.RealtimeChangesAsync(cursor);
                var update = Assert.Single(progress.ProgressUpdates);
                var job = await read.ExecutionQueueItems.SingleAsync(job => job.Id == jobId);
                Assert.Equal(job.PublicId, update.QueueItemId);
                Assert.Equal(job.LastProgressAt, update.OccurredAt);
                Assert.Equal(47, update.ProgressPercent);
                Assert.Equal(job.ProgressCurrent, update.ProgressCurrent);
                Assert.Equal(50, update.ProgressCurrent);
                Assert.Equal(100, update.ProgressTotal);
                Assert.Equal(ExecutionQueueStatuses.Running, update.Status);
                Assert.Empty(progress.Logs);
                Assert.DoesNotContain((await service.LogsByInternalIdAsync(new PagedRequest())).Items,
                    log => log.ExecutionQueueItemId == job.PublicId);
                cursor = progress.Cursor;
                await service.CompleteOwnedByInternalIdAsync(jobId, "certification-progress-test", new CompleteExecutionQueueItemRequest(true));
            }
            await using (var read = fixture.CreateContext())
            {
                var service = new ExecutionQueueService(read);
                var completed = await service.RealtimeChangesAsync(cursor);
                var update = Assert.Single(completed.ProgressUpdates);
                Assert.Equal(100, update.ProgressPercent);
                Assert.Equal(ExecutionQueueStatuses.Completed, update.Status);
                var stored = await read.ExecutionQueueItems.SingleAsync(job => job.Id == jobId);
                Assert.Equal(ExecutionQueueStatuses.Completed, stored.Status);
                Assert.Equal(stored.LastProgressAt, update.OccurredAt);
                // El log funcional de éxito conserva el umbral elegido; el aviso operativo no.
                Assert.Equal(ExecutionQueueLogLevelPolicy.ShouldWrite("Information", level) ? 1 : 0, completed.Logs.Count);
            }
        }
    }

    [Fact]
    public async Task FailedSaveLeavesNeitherProgressNorNotificationCommitted()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long jobId;
        long cursor;
        await using (var db = fixture.CreateContext())
        {
            var job = new ExecutionQueueItem { JobType = CertificationCampaignQueueJobTypes.Execute, Status = ExecutionQueueStatuses.Running };
            db.ExecutionQueueItems.Add(job);
            await db.SaveChangesAsync();
            jobId = job.Id;
            var service = new ExecutionQueueService(db);
            cursor = (await service.RealtimeChangesAsync(null)).Cursor;
            // La FK real fuerza el fallo de la misma unidad de guardado sin desactivar restricciones.
            db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
                { ExecutionQueueItemId = long.MaxValue, Level = "Information", Message = "Fallo de persistencia controlado" });
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateProgressByInternalIdAsync(jobId,
                new UpdateExecutionQueueProgressRequest(47, 50, 100, "Avance que debe revertirse")));
            Assert.Equal(547, Assert.IsType<SqlException>(failure.GetBaseException()).Number);
        }
        await using var read = fixture.CreateContext();
        var persisted = await read.ExecutionQueueItems.SingleAsync(job => job.Id == jobId);
        Assert.Equal(0, persisted.ProgressPercent);
        Assert.Null(persisted.LastProgressAt);
        Assert.Empty(await read.ExecutionQueueItemLogs.ToArrayAsync());
        var changes = await new ExecutionQueueService(read).RealtimeChangesAsync(cursor);
        Assert.Empty(changes.ProgressUpdates);
        Assert.Empty(changes.Items);
    }

    [Fact]
    public async Task NonSuccessfulClosureStillPublishesWithDiagnosticsDisabled()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var setup = fixture.CreateContext())
        {
            setup.SystemParameters.Add(new SystemParameter { Key = "ExecutionQueueItemLogLevel", Value = "None" });
            await setup.SaveChangesAsync();
        }
        foreach (var expected in new[] { ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Cancelled,
            ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Retry })
        {
            long jobId;
            long cursor;
            await using (var db = fixture.CreateContext())
            {
                var job = new ExecutionQueueItem
                {
                    JobType = CertificationCampaignQueueJobTypes.Execute, QueueName = "certification",
                    Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "certification-progress-test",
                    LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), ProgressPercent = 47, Attempts = 1, MaxAttempts = 2,
                    CancelRequested = expected == ExecutionQueueStatuses.Cancelled, PauseRequested = expected == ExecutionQueueStatuses.Paused
                };
                db.ExecutionQueueItems.Add(job);
                await db.SaveChangesAsync();
                jobId = job.Id;
                var service = new ExecutionQueueService(db);
                cursor = (await service.RealtimeChangesAsync(null)).Cursor;
                await service.CompleteOwnedByInternalIdAsync(jobId, "certification-progress-test",
                    new CompleteExecutionQueueItemRequest(false, ErrorMessage: "Fallo controlado sin operaciones externas",
                        Retryable: expected == ExecutionQueueStatuses.Retry));
            }
            await using var read = fixture.CreateContext();
            var changes = await new ExecutionQueueService(read).RealtimeChangesAsync(cursor);
            var update = Assert.Single(changes.ProgressUpdates);
            var stored = await read.ExecutionQueueItems.SingleAsync(job => job.Id == jobId);
            Assert.Equal(expected, update.Status);
            Assert.Equal(expected, stored.Status);
            Assert.Equal(stored.LastProgressAt, update.OccurredAt);
            Assert.Empty(changes.Logs);
        }
    }
}
