using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task InitialMigrationKeepsNotificationCorrelationAndFollowUpConstraints()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        Assert.Equal(SchemaLifecycleBaselineTests.ExpectedMigrationIds, await db.Database.GetAppliedMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());

        var occurrence = Occurrence("esquema-inicial-seguimiento");
        occurrence.ExecutionId = Guid.NewGuid();
        occurrence.AccessCycleKey = "ciclo-inicial";
        db.NotificationOccurrences.Add(occurrence);
        await db.SaveChangesAsync();
        db.NotificationFollowUps.Add(new NotificationFollowUp
        {
            NotificationOccurrenceId = occurrence.Id, EvidenceKey = "evidencia-inicial",
            State = "CompletedAfterRetry", OccurredAt = DateTimeOffset.UtcNow, IsFinal = true,
        });
        await db.SaveChangesAsync();

        await using (var verify = fixture.CreateContext())
        {
            var persisted = await verify.NotificationOccurrences.SingleAsync(x => x.Id == occurrence.Id);
            Assert.Equal(occurrence.ExecutionId, persisted.ExecutionId);
            Assert.Equal(occurrence.AccessCycleKey, persisted.AccessCycleKey);
            Assert.True((await verify.NotificationFollowUps.SingleAsync()).IsFinal);
        }
        await using (var duplicate = fixture.CreateContext())
        {
            duplicate.NotificationFollowUps.Add(new NotificationFollowUp
            {
                NotificationOccurrenceId = occurrence.Id, EvidenceKey = "evidencia-inicial",
                State = "CompletedAfterRetry", OccurredAt = DateTimeOffset.UtcNow,
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
            Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, new[] { 2601, 2627 });
        }
        await using (var orphan = fixture.CreateContext())
        {
            orphan.NotificationFollowUps.Add(new NotificationFollowUp
            {
                NotificationOccurrenceId = long.MaxValue, EvidenceKey = "sin-evento",
                State = "CompletedAfterRetry", OccurredAt = DateTimeOffset.UtcNow,
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => orphan.SaveChangesAsync());
            Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        }
        await using var cleanup = fixture.CreateContext();
        Assert.Single(await cleanup.NotificationFollowUps.ToListAsync());
        await cleanup.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [sataxis].[NotificationOccurrence] WHERE [Id] = {occurrence.Id}");
        Assert.Empty(await cleanup.NotificationFollowUps.ToListAsync());
    }

    [Fact]
    public async Task RecoveryKeepsHistoricalNoticeAndPersonalFlagsForEveryRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration, Status = "Failed",
            FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-2), RequestedBySysUserId = users[0].Id };
        db.ExecutionQueueItems.Add(job); await db.SaveChangesAsync();
        var occurrence = await db.NotificationOccurrences.SingleAsync();
        var original = (occurrence.Title, occurrence.Summary, occurrence.Severity, occurrence.OccurredAt);
        var first = await db.UserNotifications.SingleAsync(); first.IsRead = true; first.ReadAt = DateTimeOffset.UtcNow; first.IsArchived = true;
        var second = new UserNotification { Occurrence = occurrence, RecipientSysUserId = users[1].Id, ReceiptReason = "Responsable" };
        db.UserNotifications.Add(second); await db.SaveChangesAsync();
        job.Status = "Retry"; job.FinishedAt = null; await db.SaveChangesAsync();
        Assert.Equal("Retrying", (await Center(db, users[1]).DetailAsync(second.PublicId, default))!.Notification.State!.Code);

        job.Status = "Failed"; job.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        job.Status = "Retry"; job.FinishedAt = null; await db.SaveChangesAsync();
        job.Status = "Completed"; job.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var recoveredAt = job.FinishedAt;
        db.ChangeTracker.Clear();
        foreach (var (user, id) in new[] { (users[0], first.PublicId), (users[1], second.PublicId) })
        {
            var detail = (await Center(db, user).DetailAsync(id, default))!;
            Assert.Equal("CompletedAfterRetry", detail.Notification.State!.Code);
            Assert.Equal(recoveredAt, detail.Notification.State.ChangedAt);
            Assert.True(await db.NotificationOccurrences.AnyAsync(x => x.PublicId == detail.Notification.State.ResolutionEventId && x.Severity == "Success"));
            Assert.Equal(original.Title, detail.Notification.Title);
            Assert.Equal("El proceso finalizó con errores.", detail.Notification.Summary);
            Assert.Equal(original.Summary, detail.ProcessDetails);
            Assert.Equal(original.Severity, detail.Notification.Severity);
            Assert.Equal(original.OccurredAt, detail.Notification.OccurredAt);
            Assert.Equal(user.Id == users[0].Id, detail.Notification.IsRead);
            Assert.Equal(user.Id == users[0].Id, detail.Notification.IsArchived);
        }
        var persisted = await db.ExecutionQueueItems.SingleAsync();
        persisted.Status = "Failed"; persisted.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal("CompletedAfterRetry", (await Center(db, users[1]).DetailAsync(second.PublicId, default))!.Notification.State!.Code);
        Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == occurrence.Id));
        Assert.Equal(1, await db.NotificationFollowUps.CountAsync(x => x.NotificationOccurrenceId == occurrence.Id && x.IsFinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectorFailureRecoversOnlyFromItsOwnSuccessfulRetry(bool captureFailure)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var owner = new Person { EmployeeNumber = "RECOVERY-OWNER", FirstName = "Ana", LastName = "Prueba" };
        db.Persons.Add(owner); await db.SaveChangesAsync(); users[0].PersonId = owner.Id;
        var platform = new TechnicalPlatform { Code = "RECOVERY", Name = "Plataforma" };
        db.TechnicalPlatforms.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "RECOVERY", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "RECOVERY", Name = "Conector", TechnicalConnectionId = connection.Id, TechnicalOwnerPersonId = owner.Id };
        db.Connectors.Add(connector); await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead, EntityType = nameof(Connector), EntityId = connector.Id,
            Status = "Failed", FinishedAt = DateTimeOffset.UtcNow, RequestedBySysUserId = users[0].Id };
        if (captureFailure)
        {
            job.Status = "Running"; job.FinishedAt = null;
            db.ExecutionQueueItems.Add(job); await db.SaveChangesAsync();
            using (new NotificationExecutionScope(job.PublicId))
            {
                db.ConnectorRuns.Add(new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id,
                    RunNumber = "CAPTURE-FAILURE", Status = "Failed", FinishedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
            }
            job.Status = "Failed"; job.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        else { db.ExecutionQueueItems.Add(job); await db.SaveChangesAsync(); }
        var original = await db.NotificationOccurrences.SingleAsync(x => x.Kind == "ConnectorFailure");
        var originalNotice = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == original.Id);
        var otherJob = new ExecutionQueueItem { JobType = job.JobType, EntityType = job.EntityType, EntityId = job.EntityId,
            Status = "Completed", FinishedAt = DateTimeOffset.UtcNow, RequestedBySysUserId = users[0].Id };
        db.ExecutionQueueItems.Add(otherJob); await db.SaveChangesAsync();
        Assert.Equal("Failed", (await Center(db, users[0]).DetailAsync(originalNotice.PublicId, default))!.Notification.State!.Code);
        job.RecoveryOfFailureEventKey = $"queue:{job.PublicId:D}:{job.FinishedAt!.Value.UtcTicks}";
        job.Status = "Retry"; job.FinishedAt = null; await db.SaveChangesAsync();
        job.Status = "Completed"; job.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var recovered = (await Center(db, users[0]).DetailAsync(originalNotice.PublicId, default))!;
        Assert.Equal("Recovered", recovered.Notification.State!.Code);
        Assert.Equal(original.Title, recovered.Notification.Title);
        Assert.Equal("ConnectorFailure", recovered.Notification.Kind);
        Assert.Equal(job.FinishedAt, recovered.Notification.State.ChangedAt);
        Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ConnectorRecovery").ToListAsync());
    }

    [Fact]
    public async Task UnrelatedSuccessWarningsAndCancellationCannotClaimRecovery()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration, Status = "Failed",
            FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-1), RequestedBySysUserId = user.Id };
        db.ExecutionQueueItems.Add(job); await db.SaveChangesAsync();
        var notice = await db.UserNotifications.SingleAsync();
        db.ExecutionQueueItems.Add(new ExecutionQueueItem { JobType = job.JobType, Status = "Completed", FinishedAt = DateTimeOffset.UtcNow, RequestedBySysUserId = user.Id });
        await db.SaveChangesAsync();
        Assert.Equal("Failed", (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!.Code);
        var unrelated = Occurrence("sin-correlacion"); unrelated.ExecutionId = null;
        await SATAxis.Infrastructure.Persistence.NotificationFollowUpPersistence.GovernedResultAsync(db, unrelated, ExecutionQueueStatuses.Completed, default);
        await db.SaveChangesAsync();
        Assert.Equal("Failed", (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!.Code);
        job.Status = "Retry"; job.FinishedAt = null; await db.SaveChangesAsync();
        job.Status = "Completed"; job.FinishedAt = DateTimeOffset.UtcNow; job.ResultJson = "{\"status\":\"CompletedWithWarnings\",\"warningCount\":1}";
        await db.SaveChangesAsync();
        Assert.Equal("Warning", (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!.Code);
        Assert.False(await db.NotificationFollowUps.AnyAsync(x => x.NotificationOccurrenceId == notice.NotificationOccurrenceId && x.IsFinal));
        job.Status = "Cancelled"; job.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal("Cancelled", (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!.Code);
    }

    [Fact]
    public async Task StaleQueueCompletionCannotPersistAFalseRecovery()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration, Status = "Failed",
            FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-1), RequestedBySysUserId = user.Id };
        db.ExecutionQueueItems.Add(job); await db.SaveChangesAsync();
        job.Status = "Retry"; job.FinishedAt = null; await db.SaveChangesAsync();
        await using var stale = fixture.CreateContext();
        var staleJob = await stale.ExecutionQueueItems.SingleAsync();
        job.Status = "Running"; await db.SaveChangesAsync();
        staleJob.Status = "Completed"; staleJob.FinishedAt = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
        await using var verify = fixture.CreateContext();
        Assert.DoesNotContain(await verify.NotificationFollowUps.ToListAsync(), x => x.State == "CompletedAfterRetry");
        Assert.DoesNotContain(await verify.NotificationOccurrences.ToListAsync(), x => x.Severity == "Success");
        Assert.Equal("Running", (await verify.ExecutionQueueItems.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessRecoveryRequiresTheSameCycleAndVerificationEvidence(bool withApproval)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var task = new AccessRemediationTask { TaskNumber = "FOLLOW-UP", Status = "VerificationPending", IsDryRunOnly = false,
            ExecutedAt = DateTimeOffset.UtcNow.AddMinutes(-2), CreatedBySysUserId = user.Id, EffectiveOperationHash = "definition-1" };
        db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        var workflow = new ApprovalWorkflow { SourceType = "Access", SourceId = task.PublicId, IsCurrent = true, Status = "Approved", Title = "Solicitud" };
        // Las fixtures sin política pueden no crear un flujo; crear el ciclo explícito para este caso.
        if (withApproval && !await db.ApprovalWorkflows.AnyAsync(x => x.SourceType == "Access" && x.SourceId == task.PublicId && x.IsCurrent))
        { db.ApprovalWorkflows.Add(workflow); await db.SaveChangesAsync(); }
        var failure = Occurrence("failed-verification"); failure.Kind = "AccessVerificationResult"; failure.SourceType = "Access";
        failure.SourceId = task.PublicId; failure.Severity = "Error"; failure.OccurredAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await new NotificationPublisher(db).PublishAsync(failure, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        Assert.NotEmpty(failure.AccessCycleKey);
        var notice = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == failure.Id);
        task.Status = "Executed"; task.ExecutedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal("Failed", (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!.Code);
        task.Status = "Verified"; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var state = (await Center(db, user).DetailAsync(notice.PublicId, default))!.Notification.State!;
        Assert.Equal("Verified", state.Code); Assert.Equal(task.VerifiedAt, state.ChangedAt); Assert.NotNull(state.ResolutionEventId);

        var otherFailure = Occurrence("old-definition"); otherFailure.Kind = failure.Kind; otherFailure.SourceType = "Access";
        otherFailure.SourceId = task.PublicId; otherFailure.Severity = "Error"; otherFailure.OccurredAt = DateTimeOffset.UtcNow;
        await new NotificationPublisher(db).PublishAsync(otherFailure, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        task.EffectiveOperationHash = "definition-2"; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.False(await db.NotificationFollowUps.AnyAsync(x => x.NotificationOccurrenceId == otherFailure.Id));
        var cycle = task.NotificationCycleId;
        task.Status = "Cancelled"; await db.SaveChangesAsync();
        task.Status = "Created"; await db.SaveChangesAsync();
        Assert.NotEqual(cycle, task.NotificationCycleId);
        db.ChangeTracker.Clear();
        Assert.Equal(task.NotificationCycleId, (await db.AccessRemediationTasks.SingleAsync()).NotificationCycleId);
    }
}
