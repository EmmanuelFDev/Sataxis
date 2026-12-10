using System.Text.Json;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SuccessfulLegKeepsItsSingleResultAcrossSharedAccessCyclesAndRepeatedAttempts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = ExecutionQueueStatuses.Queued };
        var access = new AccessRemediationTask { TaskNumber = "CLOSED-LEG-194", IsDryRunOnly = false,
            Status = AccessRemediationStatuses.PendingExecution };
        db.AddRange(stage, access); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        stage.Status = ExecutionQueueStatuses.Completed; stage.Attempts = 1;
        stage.StartedAt = DateTimeOffset.UtcNow; stage.FinishedAt = stage.StartedAt;
        access.Status = AccessRemediationStatuses.Verified;
        access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt;
        await db.SaveChangesAsync();
        var first = await db.NotificationOccurrences.SingleAsync(row => row.SourceId == stage.PublicId && row.Severity == "Success");
        access.Status = AccessRemediationStatuses.Created;
        await db.SaveChangesAsync();
        access.Status = AccessRemediationStatuses.Verified;
        access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt;
        await db.SaveChangesAsync();
        Assert.Equal(first.PublicId, (await db.NotificationOccurrences.SingleAsync(row => row.SourceId == stage.PublicId
            && row.Severity == "Success")).PublicId);
        // El intento siguiente pertenece al mismo tramo ya exitoso. Sólo un
        // error comunicado admite un resultado posterior de recuperación.
        stage.Attempts = 2; stage.StartedAt = DateTimeOffset.UtcNow; stage.FinishedAt = stage.StartedAt;
        await db.SaveChangesAsync();
        var final = await db.NotificationOccurrences.SingleAsync(row => row.SourceId == stage.PublicId
            && row.Kind == OrganizationalNoticeContext.Kind && row.EventKey.Contains(":result:"));
        Assert.Equal(first.PublicId, final.PublicId);
        Assert.Equal("Success", final.Severity);
        Assert.Equal(2, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == stage.Id)).Attempts);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedAccessCompletionReevaluatesEveryDeferredOrganizationalRecovery()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = ExecutionQueueStatuses.Queued };
        var access = new AccessRemediationTask { TaskNumber = "SHARED-COMPLETION-194", Status = AccessRemediationStatuses.Failed };
        db.AddRange(stage, access); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        var shared = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = access.Id, Status = ExecutionQueueStatuses.Completed,
            FinishedAt = DateTimeOffset.UtcNow };
        db.Add(shared);
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var failure = await db.NotificationOccurrences.SingleAsync(row => row.SourceId == stage.PublicId && row.Severity == "Error");
        var query = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = assignment.PersonId, ParentExecutionQueueItemId = shared.Id,
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "compartido-194", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        db.Add(query); await db.SaveChangesAsync();
        access.Status = AccessRemediationStatuses.Verified;
        access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt;
        await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == stage.PublicId && row.Severity == "Success"));
        var continuation = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, LateRecipientContinuation>();
        ((LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
        await new ExecutionQueueService(db, recipientAccess: () => continuation)
            .CompleteOwnedByInternalIdAsync(query.Id, "compartido-194", new(true, "{}", ""));
        Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceId == stage.PublicId && row.Severity == "Success").ToArrayAsync());
        Assert.True(await db.NotificationFollowUps.AnyAsync(row => row.NotificationOccurrenceId == failure.Id && row.IsFinal));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementResultWaitsForQueriesGeneratedAfterQueueCompletion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(stage); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = assignment.PersonId, ParentExecutionQueueItemId = stage.Id,
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "cierre-194", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        db.Add(child);
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var continuation = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, LateRecipientContinuation>();
        var probe = (LateRecipientContinuation)continuation;
        ExecutionQueueItem? query = null;
        probe.Reevaluate = async () =>
        {
            // El cierre real ya hizo SaveChanges. Su continuación aún puede generar consultas.
            Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == stage.PublicId
                && row.EventKey.Contains(":result:")));
            query = new() { JobType = ExecutionQueueTypes.AccessRemediationObservation,
                ParentExecutionQueueItemId = child.Id, Status = ExecutionQueueStatuses.Queued };
            db.Add(query); await db.SaveChangesAsync();
        };
        var queue = new ExecutionQueueService(db, recipientAccess: () => continuation);
        await queue.CompleteOwnedByInternalIdAsync(child.Id, "cierre-194", new(true, "{}", ""));
        Assert.NotNull(query);
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == stage.PublicId && row.EventKey.Contains(":result:")));
        query.Status = ExecutionQueueStatuses.Completed; query.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var final = await db.NotificationOccurrences.SingleAsync(row => row.SourceId == stage.PublicId && row.EventKey.Contains(":result:"));
        Assert.True(final.OccurredAt >= query.FinishedAt);
    }

    public class LateRecipientContinuation : DispatchProxy
    {
        public Func<Task> Reevaluate { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
            => method?.Name == nameof(IApplicationConnectorAccountRecipientAccessService.ReevaluateUnusedRecipientsByInternalIdAsync)
                ? Reevaluate() : throw new InvalidOperationException("La prueba sólo admite la continuación de cierre del receptor.");
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccountPreparationCompletingLastReevaluatesItsLegAndKeepsIndependentAccountResults(bool automatic)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var requester = (await AddNoticeRecipientsAsync(db, assignment.PersonId))[0];
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued, RequestedBySysUserId = requester.Id };
        db.Add(stage); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        var registration = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            EntityType = nameof(AccessDeviation), ParentExecutionQueueItemId = stage.Id,
            Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(registration); await db.SaveChangesAsync();
        if (!automatic)
        {
            var discarded = Plan(registration.PublicId);
            discarded.Status = ExecutionQueueStatuses.Cancelled; discarded.FinishedAt = DateTimeOffset.UtcNow;
            db.Add(discarded); await db.SaveChangesAsync();
        }
        var accountPlan = Plan(registration.PublicId);
        var independentPlan = Plan(null);
        db.Add(independentPlan); await db.SaveChangesAsync();
        db.Add(accountPlan);
        if (automatic)
        {
            await db.SaveChangesAsync();
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                ParentExecutionQueueItemId = registration.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow,
                ResultJson = JsonSerializer.Serialize(new LogicalAccountAutomationResult("AwaitingAccountApplication",
                    "Cuenta pendiente de aplicación", null, accountPlan.PublicId)) });
        }
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:")));
        accountPlan.Status = ExecutionQueueStatuses.Completed; accountPlan.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.SourceId == stage.PublicId && row.Severity == "Success" && row.EventKey.Contains(":result:")
            && row.Title == "Revisión de accesos por traslado: finalizada - " + row.Reference).ToArrayAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == accountPlan.PublicId && row.Kind == "ProcessResult"));
        independentPlan.Status = ExecutionQueueStatuses.Completed; independentPlan.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceId == independentPlan.PublicId && row.Kind == "ProcessResult").ToArrayAsync());

        ExecutionQueueItem Plan(Guid? cause) => new()
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Person), EntityId = assignment.PersonId,
            Status = ExecutionQueueStatuses.Queued, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { operationVariant = "AccountCreationPlan", afterJson = JsonSerializer.Serialize(new
            {
                PersonInternalId = assignment.PersonId,
                Plan = new { Accounts = Array.Empty<object>(), AutomaticResolution = cause.HasValue
                    ? new { RegistrationId = cause.Value, CauseIds = new[] { cause.Value } } : null }
            }) })
        };
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementResultWaitsForAccountApplicationAndItsAccessPackage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued };
        var accountPlan = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = assignment.PersonId, Status = ExecutionQueueStatuses.Running };
        db.AddRange(stage, accountPlan); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        var registration = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            ParentExecutionQueueItemId = stage.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(registration); await db.SaveChangesAsync();
        var resolution = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
            ParentExecutionQueueItemId = registration.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow,
            ResultJson = JsonSerializer.Serialize(new LogicalAccountAutomationResult("AwaitingAccountApplication",
                "Cuenta pendiente de aplicación", null, accountPlan.PublicId)) };
        db.Add(resolution);
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:")));
        var receipt = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            ParentExecutionQueueItemId = stage.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(receipt); await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:")));
        var package = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            ParentExecutionQueueItemId = stage.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(package); await db.SaveChangesAsync();
        accountPlan.Status = ExecutionQueueStatuses.Completed; accountPlan.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:")));
        package.Status = ExecutionQueueStatuses.Completed; package.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.SourceId == stage.PublicId && row.Severity == "Success" && row.EventKey.Contains(":result:")
            && row.Title == "Revisión de accesos por traslado: finalizada - " + row.Reference).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementResultDoesNotRepeatWhenTerminalEvidenceIsEnriched()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued };
        db.Add(stage); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Move", assignment.Id, assignment.ValidFrom, default);
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var first = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.SourceId == stage.PublicId && row.Severity == "Success" && row.EventKey.Contains(":result:")
            && row.Title == "Revisión de accesos por traslado: finalizada - " + row.Reference);
        db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            ParentExecutionQueueItemId = stage.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await OrganizationalNoticeService.PublishChangesAsync(db, [stage], default);
        await db.SaveChangesAsync();
        Assert.Equal(first.PublicId, (await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.SourceId == stage.PublicId && row.Severity == "Success" && row.EventKey.Contains(":result:")
            && row.Title == "Revisión de accesos por traslado: finalizada - " + row.Reference)).PublicId);
    }
}
