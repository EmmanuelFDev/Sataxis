using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PausingKeepsRuntimeProgressAndRollsBackItsQueueChangesWithoutBlockingTheGovernedHeartbeat()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true); var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId, InitialRecurrenceRequest(seed.Campaign, 10), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        await GovernPoliciesAsync(db, seed.Approver);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync();
        seed.Campaign.RecurrenceGeneratedOccurrences = 3; seed.Campaign.NextOccurrenceAt = DateTimeOffset.UtcNow.AddDays(50);
        seed.Campaign.Status = CertificationCampaignStatuses.Running;
        var future = new ExecutionQueueItem { QueueName = ExecutionQueueNames.Certification, JobType = CertificationCampaignQueueJobTypes.Execute,
            EntityType = nameof(CertificationCampaign), EntityId = seed.Campaign.Id, Status = ExecutionQueueStatuses.Scheduled,
            PayloadJson = "{\"scheduledOccurrenceAt\":\"2027-01-01T00:00:00Z\"}" };
        db.Add(future); await db.SaveChangesAsync(); var nextAt = seed.Campaign.NextOccurrenceAt;
        await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var count = await db.AuditLogs.CountAsync(); var heartbeat = false;
        var audit = new CallbackAudit(async action =>
        {
            if (action != "CertificationCampaignRecurrencePaused") return;
            await WriteHeartbeatAsync(db, task.Id); heartbeat = true;
            throw new InvalidOperationException("Fallo simulado tras aplicar la pausa.");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null, audit).ApplyScheduleByInternalTaskIdAsync(task.Id));
        Assert.True(heartbeat);
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.CertificationCampaigns.SingleAsync(); Assert.Equal(CertificationCampaignStatuses.Running, unchanged.Status);
            Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, unchanged.RecurrenceStatus); Assert.Equal(3, unchanged.RecurrenceGeneratedOccurrences);
            Assert.Equal(nextAt, unchanged.NextOccurrenceAt); Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == future.Id)).Status);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt); Assert.Equal(count, await verify.AuditLogs.CountAsync());
            Assert.Equal(42, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).ProgressPercent);
        }
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        await using var completed = fixture.CreateContext(); var paused = await completed.CertificationCampaigns.SingleAsync();
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Paused, paused.RecurrenceStatus); Assert.Equal(3, paused.RecurrenceGeneratedOccurrences);
        Assert.Equal(nextAt, paused.NextOccurrenceAt); Assert.Equal(ExecutionQueueStatuses.Cancelled, (await completed.ExecutionQueueItems.SingleAsync(x => x.Id == future.Id)).Status);
        Assert.NotNull((await completed.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    private static async Task WriteHeartbeatAsync(SataxisDbContext db, long taskId)
    {
        await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
        await using var command = connection.CreateCommand(); command.CommandTimeout = 4;
        command.CommandText = "UPDATE [sataxis].[ExecutionQueueItem] SET [LastHeartbeatAt]=SYSUTCDATETIME(),[ProgressPercent]=42 WHERE [Id]=@id";
        command.Parameters.AddWithValue("@id", taskId); Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private sealed class CallbackAudit(Func<string, Task> write) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => write(action);
    }
}
