using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementNoticesFinishEachLegIndependentlyAndNotifyBothKindsOfOwners()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var start = DateTimeOffset.UtcNow.AddMinutes(1);
        var end = start.AddMinutes(3);
        SysUser requester;
        Guid operationId;
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            requester = (await AddNoticeRecipientsAsync(db, source.PersonId))[0];
            var clock = new NoticeClock(start);
            var service = Service(db, clock);
            Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId,
                new(seed.Target, start, true, end, Convert.ToBase64String(source.RowVersion), "Motivo privado"))).Status);
            var rootId = await RunningAsync(db, ExecutionOperationTypes.Move);
            var requested = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
            requested.RequestedBySysUserId = requester.Id;
            operationId = requested.PublicId;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, rootId)).Status);
            var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = start;
            var legs = await db.ExecutionQueueItems.Where(row => row.ParentExecutionQueueItemId == rootId)
                .OrderBy(row => row.AvailableAt).ToArrayAsync();
            Assert.Equal(2, legs.Length);
            legs[0].Status = ExecutionQueueStatuses.Completed; legs[0].FinishedAt = start;
            await db.SaveChangesAsync();
            await OrganizationalNoticeService.DiscoverDueAsync(db, start, default);
            await db.SaveChangesAsync();
            var notices = await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind).ToArrayAsync();
            Assert.True(notices.Length == 2, string.Join("; ", notices.Select(row => row.Title)) + " / "
                + System.Text.Json.JsonSerializer.Serialize((await GovernedOperationSummaryQuery.ForTasksAsync(db, [legs[0].Id], true, default)).Single().Summary));
            Assert.Contains(notices, row => row.Title == OrganizationalNoticeContext.MovementStartedTitle + ": " + row.Reference);
            Assert.Contains(notices, row => row.Title == "Revisión de accesos por traslado: finalizada — " + row.Reference);
            Assert.Equal(ExecutionQueueStatuses.Scheduled, legs[1].Status);
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Title.StartsWith("Trabajos derivados"));
            foreach (var notice in notices)
                Assert.Equal(5, await db.UserNotifications.CountAsync(row => row.NotificationOccurrenceId == notice.Id));
            await OrganizationalNoticeService.DiscoverDueAsync(db, end, default);
            legs[1].Status = ExecutionQueueStatuses.Completed; legs[1].FinishedAt = end;
            await db.SaveChangesAsync();
            await OrganizationalNoticeService.DiscoverDueAsync(db, end, default);
            await db.SaveChangesAsync();
        }
        await using var check = fixture.CreateContext();
        var events = await check.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind).ToArrayAsync();
        Assert.Equal(4, events.Length);
        Assert.Equal(20, await check.UserNotifications.CountAsync());
        Assert.Contains(events, row => row.Title == OrganizationalNoticeContext.ReturnStartedTitle + ": " + row.Reference && row.OccurredAt == end);
        Assert.Contains(events, row => row.Title == "Revisión de accesos por retorno: finalizada — " + row.Reference);
        Assert.All(events, row => Assert.DoesNotContain("Motivo privado", row.Summary));
        Assert.All(await check.UserNotifications.Where(row => row.RecipientSysUserId == requester.Id).ToArrayAsync(), row =>
        {
            Assert.Contains("Solicitante", row.ReceiptReason);
            Assert.Contains("Persona afectada", row.ReceiptReason);
        });
        var results = await new UserNotificationCenterService(check, new NoticeActor(requester))
            .OperationResultsAsync(new() { TaskIds = [operationId], ReceivedAfter = start.AddMinutes(-1) }, default);
        Assert.Equal(2, results.Count);
        Assert.Equal(2, results.Select(row => row.Notification.Id).Distinct().Count());
        Assert.All(results, row => Assert.Equal(operationId, row.TaskId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationalBasicNoticeIsPersonalAndDoesNotExposeTaskContext()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        SysUser recipient;
        Guid noticeId;
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
            var users = await AddNoticeRecipientsAsync(db, assignment.PersonId);
            recipient = users[0];
            var task = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
                PayloadJson = "{\"reason\":\"SECRETO-PRIVADO\"}", Status = "Queued", AvailableAt = DateTimeOffset.UtcNow };
            db.Add(task); await db.SaveChangesAsync();
            await OrganizationalNoticeService.CaptureAsync(db, task, "Assignment", assignment.Id,
                DateTimeOffset.UtcNow, default);
            await db.SaveChangesAsync();
            noticeId = await db.UserNotifications.Where(row => row.RecipientSysUserId == recipient.Id).Select(row => row.PublicId).SingleAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var center = new UserNotificationCenterService(db, new NoticeActor(recipient));
            var summary = await center.SummaryAsync(default);
            Assert.Equal(1, summary.UnreadCount);
            var eventSummary = Assert.Single(summary.Recent).Event;
            Assert.NotNull(eventSummary);
            Assert.Contains(eventSummary.Facts, fact => fact.Label == "Modalidad" && fact.Value == "Manual");
            var detail = await center.DetailAsync(noticeId, default);
            Assert.NotNull(detail);
            Assert.Null(detail.Context);
            Assert.False(detail.CanOpenOrigin);
            Assert.Empty(detail.Resources!);
            Assert.Empty(detail.ApprovalSteps);
            Assert.DoesNotContain("SECRETO", System.Text.Json.JsonSerializer.Serialize(detail));
            Assert.False(detail.Notification.CanApprove);
            Assert.Equal(eventSummary.Resource, detail.Notification.Event!.Resource);
            Assert.True(eventSummary.Facts.SequenceEqual(detail.Notification.Event.Facts));
            await center.SetStateAsync(noticeId, true, false, default);
            var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
            db.SysRoles.Add(role); await db.SaveChangesAsync();
            var link = new SysUserRole { SysUserId = recipient.Id, SysRoleId = role.Id };
            db.SysUserRoles.Add(link); await db.SaveChangesAsync();
            Assert.NotNull((await center.DetailAsync(noticeId, default))!.Context);
            db.SysUserRoles.Remove(link); await db.SaveChangesAsync();
            var basicAgain = await center.DetailAsync(noticeId, default);
            Assert.Null(basicAgain!.Context);
            Assert.True(basicAgain.Notification.IsRead);
            Assert.Equal(1, await db.UserNotifications.CountAsync(row => row.RecipientSysUserId == recipient.Id));
            var other = await db.SysUsers.SingleAsync(row => row.Username == "notice-1");
            Assert.Null(await new UserNotificationCenterService(db, new NoticeActor(other)).DetailAsync(noticeId, default));
        }
        await using var check = fixture.CreateContext();
        Assert.True((await check.UserNotifications.SingleAsync(row => row.PublicId == noticeId)).IsRead);
        Assert.Contains(await check.UserNotifications.ToArrayAsync(), row => row.PublicId != noticeId && !row.IsRead);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SecondaryAssignmentNoticesReportNaturalExpiry() => SecondaryAssignmentNoticesAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingPersonUserOrInactiveOwnerDoesNotSuppressOtherLegitimateRecipients()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, assignment.PersonId);
        users[0].IsDeleted = true; users[0].IsActive = false;
        users[1].IsActive = false;
        var requester = new SysUser { Username = "requester-without-person", Email = "requester-without-person@example.invalid", IsActive = true };
        db.Add(requester); await db.SaveChangesAsync();
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = "Queued", AvailableAt = DateTimeOffset.UtcNow, RequestedBySysUserId = requester.Id };
        db.Add(stage); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        await db.SaveChangesAsync();
        var receipts = await db.UserNotifications.ToArrayAsync();
        Assert.Equal(2, receipts.Length);
        Assert.Contains(receipts, row => row.RecipientSysUserId == requester.Id && row.ReceiptReason == "Solicitante");
        Assert.Contains(receipts, row => row.RecipientSysUserId == users[2].Id && row.ReceiptReason.Contains("Posición"));
        Assert.DoesNotContain(receipts, row => row.RecipientSysUserId == users[0].Id || row.RecipientSysUserId == users[1].Id);
        Assert.False(await new UserNotificationCenterService(db, new NoticeActor(users[1])).CanUseCenterAsync(default));
        var basic = await new UserNotificationCenterService(db, new NoticeActor(requester)).DetailAsync(
            receipts.Single(row => row.RecipientSysUserId == requester.Id).PublicId, default);
        Assert.NotNull(basic); Assert.Null(basic.Context);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualReturnNoticeKeepsBothRequestersAndReversesEndpoints() => ManualReturnNoticeAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ScheduledManualReturnNoticeWaitsForItsOwnEffectiveTime() => ManualReturnNoticeAsync(true);

    private async Task ManualReturnNoticeAsync(bool future)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, source.PersonId);
        var clock = new NoticeClock(DateTimeOffset.UtcNow);
        var service = Service(db, clock);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId,
            new(seed.Target, clock.Now, true, clock.Now.AddHours(1), Convert.ToBase64String(source.RowVersion)))).Status);
        var moveId = await RunningAsync(db, ExecutionOperationTypes.Move);
        var move = await db.ExecutionQueueItems.SingleAsync(row => row.Id == moveId);
        move.RequestedBySysUserId = users[0].Id; await db.SaveChangesAsync();
        await service.ApplyMovementByInternalIdAsync(source.Id, moveId);
        move.Status = ExecutionQueueStatuses.Completed; move.FinishedAt = clock.Now;
        var outbound = await db.ExecutionQueueItems.SingleAsync(row => row.ParentExecutionQueueItemId == moveId && row.EntityId != source.Id
            && row.OperationType == ExecutionOperationTypes.Move && row.AvailableAt == clock.Now);
        outbound.Status = ExecutionQueueStatuses.Completed; outbound.FinishedAt = clock.Now;
        await db.SaveChangesAsync();
        clock.Now = clock.Now.AddMinutes(1);
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        var returnAt = future ? clock.Now.AddMinutes(1) : clock.Now;
        var request = new CancelOrganizationalPlanRequest(Convert.ToBase64String(movement.RowVersion), "Volver") { EffectiveAt = future ? returnAt : null };
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelMovementAsync(movement.PublicId, request)).Status);
        var returnId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
        (await db.ExecutionQueueItems.SingleAsync(row => row.Id == returnId)).RequestedBySysUserId = users[1].Id;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, returnId)).Status);
        var phase = await db.ExecutionQueueItems.SingleAsync(row => row.ParentExecutionQueueItemId == returnId);
        var context = OrganizationalNoticeMetadata.Read(phase)!;
        Assert.False(context.Automatic);
        Assert.Equal(users[1].Id, context.RequesterId);
        Assert.Equal(users[0].Id, context.OriginalRequesterId);
        Assert.Equal(await db.OrganizationUnitPositions.Where(pair => pair.PublicId == seed.Target).Select(pair => pair.Id).SingleAsync(), context.Origin!.PairId);
        Assert.Equal(source.OrganizationUnitPositionId, context.Destination!.PairId);
        if (future)
        {
            Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), row => row.Title == "Retorno a Unidad–Posición programado: " + row.Reference);
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Title == OrganizationalNoticeContext.ReturnStartedTitle + ": " + row.Reference);
        }
        await OrganizationalNoticeService.DiscoverDueAsync(db, returnAt, default);
        await db.SaveChangesAsync();
        var effective = await db.NotificationOccurrences.SingleAsync(row => row.Title == OrganizationalNoticeContext.ReturnStartedTitle + ": " + row.Reference);
        Assert.Equal(returnAt, effective.OccurredAt);
        var receipts = await db.UserNotifications.Where(row => row.NotificationOccurrenceId == effective.Id).ToArrayAsync();
        Assert.Equal(5, receipts.Length);
        Assert.Contains(receipts, row => row.RecipientSysUserId == users[0].Id && row.ReceiptReason.Contains("traslado original"));
        Assert.Contains(receipts, row => row.RecipientSysUserId == users[1].Id && row.ReceiptReason.Contains("Solicitante"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SecondaryAssignmentNoticesReportFutureCancellation() => SecondaryAssignmentNoticesAsync(true);

    private async Task SecondaryAssignmentNoticesAsync(bool cancel)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var now = DateTimeOffset.UtcNow;
        var starts = cancel ? now.AddDays(1) : now.AddMinutes(-1);
        var ends = starts.AddHours(1);
        await using (var db = fixture.CreateContext())
        {
            var person = await db.Persons.SingleAsync();
            var users = await AddNoticeRecipientsAsync(db, person.Id);
            var result = await Service(db).CreateAsync(new(seed.Person, seed.Target, false, starts, ends));
            Assert.True((int)result.Status < 400, System.Text.Json.JsonSerializer.Serialize(result.Value));
            if (await db.ExecutionQueueItems.AnyAsync(row => row.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle))
            {
                var creationId = await RunningAsync(db, ExecutionOperationTypes.AssignRelation, nameof(Person));
                var creation = await db.ExecutionQueueItems.SingleAsync(row => row.Id == creationId);
                if (cancel)
                {
                    creation.RequestedBySysUserId = users[1].Id;
                    await db.SaveChangesAsync();
                }
                await Service(db).ApplyDefinitionByInternalTaskIdAsync(creationId);
                creation.Status = ExecutionQueueStatuses.Completed; creation.FinishedAt = now;
                await db.SaveChangesAsync();
            }
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync(row => !row.IsPrimary);
            var stage = await db.ExecutionQueueItems.SingleAsync(row => row.EntityId == assignment.Id);
            var assignmentNotice = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind);
            Assert.Equal((cancel ? "Asignación de Unidad–Posición programada: " : "Asignación de Unidad–Posición vigente: ") + assignmentNotice.Reference,
                assignmentNotice.Title);
            if (cancel)
            {
                var response = await Service(db).CancelFutureAsync(assignment.PublicId, new("Cancelar programación"));
                Assert.Equal(UseCaseHttpStatus.Created, response.Status);
                var rootId = await RunningAsync(db, ExecutionOperationTypes.Delete);
                var cancellation = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
                cancellation.RequestedBySysUserId = users[3].Id;
                cancellation.Status = ExecutionQueueStatuses.Failed; cancellation.FinishedAt = now;
                await db.SaveChangesAsync();
                Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceId == cancellation.PublicId
                    && row.EventKey.Contains(":unapplied:"));
                cancellation.Status = ExecutionQueueStatuses.Running; cancellation.FinishedAt = null;
                await db.SaveChangesAsync();
                await Service(db).ApplyCancelFutureByInternalIdAsync(assignment.Id, rootId);
                cancellation.Status = ExecutionQueueStatuses.Completed; cancellation.FinishedAt = now.AddSeconds(1);
                await db.SaveChangesAsync();
                Assert.Contains(await db.NotificationFollowUps.ToArrayAsync(), row => row.State == "CompletedAfterRetry" && row.IsFinal);
                Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceId == cancellation.PublicId
                    && row.Kind == "ProcessResult");
                await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(ends);
                var events = await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind).ToArrayAsync();
                Assert.Contains(events, row => row.Title == "Asignación programada de Unidad–Posición cancelada: " + row.Reference);
                var cancelled = events.Single(row => row.Title == "Asignación programada de Unidad–Posición cancelada: " + row.Reference);
                Assert.Contains(await db.UserNotifications.Where(row => row.NotificationOccurrenceId == cancelled.Id).ToArrayAsync(),
                    row => row.RecipientSysUserId == users[1].Id && row.ReceiptReason.Contains("programación cancelada"));
                Assert.DoesNotContain(events, row => row.Title == "Asignación de Unidad–Posición vigente: " + row.Reference
                    || row.Title == OrganizationalNoticeContext.ReturnStartedTitle + ": " + row.Reference);
            }
            else
            {
                stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = now;
                await db.SaveChangesAsync();
                Assert.Equal(1, await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(ends));
                var expiry = await db.ExecutionQueueItems.SingleAsync(row => row.EntityId == assignment.Id && row.OperationType == ExecutionOperationTypes.RemoveRelation);
                expiry.Status = ExecutionQueueStatuses.Completed; expiry.FinishedAt = ends;
                await db.SaveChangesAsync();
                await OrganizationalNoticeService.DiscoverDueAsync(db, ends, default);
                await db.SaveChangesAsync();
                var events = await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind).ToArrayAsync();
                Assert.Equal(4, events.Length);
                Assert.Contains(events, row => row.Title == "Asignación de Unidad–Posición vencida: " + row.Reference);
                Assert.DoesNotContain(events, row => row.Title == OrganizationalNoticeContext.ReturnStartedTitle + ": " + row.Reference);
                Assert.All(events, row => Assert.Equal(3, db.UserNotifications.Count(receipt => receipt.NotificationOccurrenceId == row.Id)));
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TwoSchedulersPublishOneEffectiveNoticeAndRollbackLeavesNoReceipt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        var due = DateTimeOffset.UtcNow.AddDays(1);
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
            await AddNoticeRecipientsAsync(db, assignment.PersonId);
            assignment.ValidFrom = due;
            await db.SaveChangesAsync();
            var task = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = "Scheduled", AvailableAt = due };
            db.Add(task); await db.SaveChangesAsync();
            await OrganizationalNoticeService.CaptureAsync(db, task, "Assignment", assignment.Id, due, default);
            await db.SaveChangesAsync();
        }
        await using (var rollback = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(rollback, async ct =>
            {
                await new PersonOrganizationalAssignmentExpirationService(rollback).DiscoverDueAsync(due, ct);
                throw new InvalidOperationException("Rollback de prueba");
            }, default));
        }
        await using (var check = fixture.CreateContext())
            Assert.DoesNotContain(await check.NotificationOccurrences.ToArrayAsync(), row => row.EventKey.EndsWith(":effective"));
        var firstHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        async Task FirstAsync()
        {
            await using var db = fixture.CreateContext();
            await SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(db, async ct =>
            {
                await SATAxis.Infrastructure.Persistence.ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
                firstHeld.SetResult();
                await release.Task.WaitAsync(ct);
                await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(due, ct);
            }, timeout.Token);
        }
        var first = FirstAsync();
        await firstHeld.Task.WaitAsync(timeout.Token);
        await using var secondContext = fixture.CreateContext();
        var second = new PersonOrganizationalAssignmentExpirationService(secondContext).DiscoverDueAsync(due, timeout.Token);
        try { Assert.False(second.IsCompleted); }
        finally { release.SetResult(); }
        await Task.WhenAll(first, second);
        await using var final = fixture.CreateContext();
        Assert.Single(await final.NotificationOccurrences.Where(row => row.EventKey.EndsWith(":effective")).ToArrayAsync());
        Assert.Equal(3, await final.UserNotifications.CountAsync(row => row.Occurrence.EventKey.EndsWith(":effective")));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SiblingAccountPreparationBlocksOnlyItsOwnLegResult()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = "Completed", FinishedAt = now };
        db.Add(root); await db.SaveChangesAsync();
        var leg = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = "Queued",
            AvailableAt = now, ParentExecutionQueueItemId = root.Id, EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id };
        db.Add(leg); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, leg, "Assignment", assignment.Id, assignment.ValidFrom, default);
        var preparation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
            RequestSource = ScheduledLogicalAccountPreparation.Source, Status = "Queued", ParentExecutionQueueItemId = root.Id,
            EntityType = leg.EntityType, EntityId = leg.EntityId,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { OriginId = leg.Id,
                ApplicationId = Guid.NewGuid(), ConnectorId = Guid.NewGuid(), EffectiveAt = assignment.ValidFrom }) };
        db.Add(preparation); await db.SaveChangesAsync();
        leg.Status = "Completed"; leg.FinishedAt = now;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.EventKey.Contains(":result:"));
        preparation.Status = "Completed"; preparation.FinishedAt = now;
        await db.SaveChangesAsync();
        await OrganizationalNoticeService.DiscoverDueAsync(db, now, default);
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind && row.EventKey.Contains(":result:")).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonCreationKeepsItsBroaderResultAlongsideAssignmentNotices()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = assignment.PersonId, OperationType = ExecutionOperationTypes.Create,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { operationVariant = PersonDefinitionModelCommand.Creation }),
            Status = ExecutionQueueStatuses.Queued };
        db.Add(root); await db.SaveChangesAsync();
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued, ParentExecutionQueueItemId = root.Id, AvailableAt = DateTimeOffset.UtcNow };
        db.Add(stage); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        root.Status = stage.Status = ExecutionQueueStatuses.Completed;
        root.FinishedAt = stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceId == root.PublicId && row.Kind == "ProcessResult");
        Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), row => row.SourceId == stage.PublicId && row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedMovementProposalNotifiesItsAudienceWithoutClaimingAnEffectiveMoveAndRecoversByItsOwnTask()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            var users = await AddNoticeRecipientsAsync(db, source.PersonId);
            var service = Service(db);
            var response = await service.MoveAsync(source.PublicId, new(seed.Target, DateTimeOffset.UtcNow.AddDays(1),
                false, null, Convert.ToBase64String(source.RowVersion), "Motivo privado de propuesta"));
            Assert.Equal(UseCaseHttpStatus.Created, response.Status);
            var rootId = await RunningAsync(db, ExecutionOperationTypes.Move);
            var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
            root.RequestedBySysUserId = users[0].Id;
            root.Status = ExecutionQueueStatuses.Failed; root.FinishedAt = DateTimeOffset.UtcNow;
            root.ErrorMessage = "ERROR TÉCNICO PRIVADO";
            await db.SaveChangesAsync();
            var failed = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind);
            Assert.StartsWith("No se pudo aplicar", failed.Title);
            Assert.DoesNotContain("PRIVADO", failed.Summary);
            Assert.Equal(5, await db.UserNotifications.CountAsync(row => row.NotificationOccurrenceId == failed.Id));
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Title == OrganizationalNoticeContext.MovementStartedTitle + ": " + row.Reference);
            var feedback = await new UserNotificationCenterService(db, new NoticeActor(users[0])).OperationResultsAsync(
                new() { TaskIds = [root.PublicId], ReceivedAfter = root.FinishedAt.Value.AddMinutes(-1) }, default);
            var failureResult = Assert.Single(feedback);
            Assert.Equal(ExecutionQueueStatuses.Failed, failureResult.Outcome);
            Assert.False(failureResult.ModelApplied);
            root.Status = ExecutionQueueStatuses.Running; root.FinishedAt = null;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, root.Id)).Status);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        await using var check = fixture.CreateContext();
        Assert.Contains(await check.NotificationOccurrences.ToArrayAsync(), row => row.Title == "Traslado aplicado tras reintento: " + row.Reference);
        Assert.Contains(await check.NotificationFollowUps.ToArrayAsync(), row => row.State == "CompletedAfterRetry" && row.IsFinal);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedAccessOriginBlocksLegUntilDomainVerificationEvenWithoutAChildQueue()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow };
        var access = new AccessRemediationTask { TaskNumber = "SHARED-ORG", Status = AccessRemediationStatuses.PendingExecution };
        db.AddRange(stage, access); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.EventKey.Contains(":result:"));
        access.Status = AccessRemediationStatuses.Verified;
        access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt;
        await db.SaveChangesAsync();
        await OrganizationalNoticeService.DiscoverDueAsync(db, DateTimeOffset.UtcNow, default);
        await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind
            && row.EventKey.Contains(":result:")).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedAccessClosureQueryInAnotherTreeBlocksAndRecoversOnlyItsOwnLeg()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = "Queued", AvailableAt = DateTimeOffset.UtcNow };
        var access = new AccessRemediationTask { IsDryRunOnly = false, TaskNumber = "SHARED-CLOSURE-CAUSE", Status = AccessRemediationStatuses.Verified,
            RemediationType = "GovernedPermissionRevoke", VerifiedAt = DateTimeOffset.UtcNow };
        var closing = new AccessRemediationTask { IsDryRunOnly = false, TaskNumber = "SHARED-CLOSURE-QUERY", Status = AccessRemediationStatuses.PendingExecution,
            RemediationType = AccessRemediationTypes.RecipientClosureVerification };
        db.AddRange(stage, access, closing); await db.SaveChangesAsync();
        var foreign = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = access.Id, Status = "Completed", FinishedAt = DateTimeOffset.UtcNow };
        db.Add(foreign); await db.SaveChangesAsync();
        var query = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = closing.Id, ParentExecutionQueueItemId = foreign.Id,
            OperationType = ExecutionOperationTypes.Query, Status = "Queued" };
        db.Add(query); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = query.Id, AccessRemediationTaskId = closing.Id });
        stage.Status = "Completed"; stage.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), notice => notice.SourceId == stage.PublicId && notice.EventKey.Contains(":result:"));
        closing.Status = AccessRemediationStatuses.Failed; query.Status = "Failed"; query.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var failed = await db.NotificationOccurrences.SingleAsync(notice => notice.SourceId == stage.PublicId && notice.Severity == "Error");
        closing.Status = AccessRemediationStatuses.Verified; closing.VerifiedAt = DateTimeOffset.UtcNow;
        query.Status = "Completed"; query.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Contains(await db.NotificationOccurrences.ToArrayAsync(), notice => notice.SourceId == stage.PublicId && notice.Severity == "Success");
        Assert.Contains(await db.NotificationFollowUps.ToArrayAsync(), follow => follow.NotificationOccurrenceId == failed.Id && follow.IsFinal);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SharedAccessRecoveryResolvesOnlyTheSameCycle() => SharedAccessRecoveryAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ReopenedSharedAccessDoesNotResolveThePreviousCycleFailure() => SharedAccessRecoveryAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task WarningsDoNotResolveAnEarlierOrganizationalAccessFailure() => TerminalOrganizationalResultAsync("Completed");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RejectedAccessKeepsTheEffectiveAssignmentAndPersonalHistory() => TerminalOrganizationalResultAsync("Rejected");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CancelledAccessKeepsTheEffectiveAssignmentWithoutClaimingPhysicalRollback() => TerminalOrganizationalResultAsync("Cancelled");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CancelledAccessWithoutPreviousFailureProducesOneWarning() => TerminalOrganizationalResultAsync("Cancelled", priorFailure: false);

    private async Task TerminalOrganizationalResultAsync(string outcome, bool priorFailure = true)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id, Status = "Queued", AvailableAt = DateTimeOffset.UtcNow };
        var access = new AccessRemediationTask { TaskNumber = "TERMINAL-ORG", Status = AccessRemediationStatuses.PendingExecution };
        db.AddRange(stage, access); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        stage.Status = "Completed"; stage.FinishedAt = DateTimeOffset.UtcNow;
        if (!priorFailure)
        {
            access.Status = outcome;
            await db.SaveChangesAsync();
            var warning = Assert.Single(await db.NotificationOccurrences.Where(notice =>
                notice.SourceId == stage.PublicId && notice.EventKey.Contains(":result:")).ToListAsync());
            Assert.Equal("Warning", warning.Severity);
            Assert.Contains("cancelaciones", warning.Title);
            Assert.False(assignment.IsDeleted); Assert.Null(assignment.ValidTo);
            var detail = await new UserNotificationCenterService(db, new NoticeActor(users[0])).DetailAsync(
                await db.UserNotifications.Where(row => row.NotificationOccurrenceId == warning.Id &&
                    row.RecipientSysUserId == users[0].Id).Select(row => row.PublicId).SingleAsync(), default);
            Assert.Equal("Cancelado", detail!.Notification.Event!.Outcome);
            Assert.Equal("Cancelled", detail.Notification.State!.Code);
            return;
        }
        access.Status = AccessRemediationStatuses.Failed;
        await db.SaveChangesAsync();
        var failure = await db.NotificationOccurrences.SingleAsync(notice => notice.SourceId == stage.PublicId && notice.Severity == "Error");
        var read = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == failure.Id && row.RecipientSysUserId == users[0].Id);
        var archived = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == failure.Id && row.RecipientSysUserId == users[1].Id);
        read.IsRead = true; read.ReadAt = DateTimeOffset.UtcNow; archived.IsArchived = true;
        await db.SaveChangesAsync();
        access.Status = outcome == "Completed" ? AccessRemediationStatuses.Verified : outcome;
        if (outcome == "Completed") { access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt; }
        stage.ResultJson = outcome == "Completed" ? "{\"status\":\"CompletedWithWarnings\",\"warningCount\":1}" : "{}";
        await db.SaveChangesAsync();
        // Después del primer fallo sólo una recuperación completa publica
        // otro final. Un rechazo, cancelación o advertencia conserva el error.
        var final = Assert.Single(await db.NotificationOccurrences.Where(notice =>
            notice.SourceId == stage.PublicId && notice.EventKey.Contains(":result:")).ToListAsync());
        Assert.Equal(failure.Id, final.Id);
        Assert.Equal("Error", final.Severity);
        Assert.True(read.IsRead); Assert.True(archived.IsArchived);
        Assert.False(assignment.IsDeleted); Assert.Null(assignment.ValidTo);
        Assert.DoesNotContain(await db.NotificationFollowUps.ToArrayAsync(),
            follow => follow.NotificationOccurrenceId == failure.Id && follow.IsFinal);
        Assert.Equal(outcome == "Completed" ? AccessRemediationStatuses.Verified : outcome,
            (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == access.Id)).Status);
    }

    private async Task SharedAccessRecoveryAsync(bool reopen)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var stage = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow };
        var access = new AccessRemediationTask { IsDryRunOnly = false, TaskNumber = "SHARED-RECOVERY", Status = AccessRemediationStatuses.PendingExecution };
        db.AddRange(stage, access); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, stage, "Assignment", assignment.Id, assignment.ValidFrom, default);
        db.Set<AccessRemediationTaskOrigin>().Add(new() { ExecutionQueueItemId = stage.Id, AccessRemediationTaskId = access.Id });
        await db.SaveChangesAsync();
        stage.Status = ExecutionQueueStatuses.Completed; stage.FinishedAt = DateTimeOffset.UtcNow;
        access.Status = AccessRemediationStatuses.Failed;
        await db.SaveChangesAsync();
        var failure = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind && row.Severity == "Error");
        if (reopen)
        {
            access.Status = AccessRemediationStatuses.Created;
            await db.SaveChangesAsync();
        }
        access.Status = AccessRemediationStatuses.Verified;
        access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = access.ExecutedAt;
        await db.SaveChangesAsync();
        var success = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind && row.Severity == "Success");
        Assert.Equal(!reopen, failure.AccessCycleKey == success.AccessCycleKey);
        Assert.Equal(!reopen, await db.NotificationFollowUps.AnyAsync(row => row.NotificationOccurrenceId == failure.Id && row.IsFinal));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DueNoticeDiscoveryCrossesPagesAndRetentionDoesNotRedeliverOldFacts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, assignment.PersonId);
        // Historia importada: no es una programación admitida de esta familia y no se decodifica.
        using (new SATAxis.Infrastructure.Persistence.NotificationPublicationScope())
        {
            var historicalAt = DateTimeOffset.UtcNow.AddDays(-200);
            db.AddRange(Enumerable.Range(0, 3000).Select(_ => new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = "Completed", AvailableAt = historicalAt, FinishedAt = historicalAt,
                PayloadJson = "{\"organizationalNotice\":null,\"historiaImportada\":true}"
            }));
            await db.SaveChangesAsync();
        }
        var due = DateTimeOffset.UtcNow.AddDays(1);
        assignment.ValidFrom = due;
        var context = new OrganizationalNoticeContext(1, "Assignment", assignment.PersonId, "Persona de prueba", assignment.Id,
            null, null, due, false, null, null, null);
        var stages = Enumerable.Range(0, 105).Select(_ => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = assignment.Id, Status = ExecutionQueueStatuses.Scheduled, AvailableAt = due
        }).ToArray();
        foreach (var stage in stages) OrganizationalNoticeMetadata.Write(stage, context);
        db.AddRange(stages); await db.SaveChangesAsync();
        await OrganizationalNoticeService.DiscoverDueAsync(db, due, default);
        await db.SaveChangesAsync();
        Assert.Equal(105, await db.NotificationOccurrences.CountAsync(row => row.Kind == OrganizationalNoticeContext.Kind));
        Assert.Equal(105, await db.UserNotifications.CountAsync());
        var old = DateTimeOffset.UtcNow.AddDays(-200);
        foreach (var receipt in await db.UserNotifications.Include(row => row.Occurrence).ToArrayAsync())
        {
            receipt.IsRead = true; receipt.ReadAt = old; receipt.Occurrence.OccurredAt = old;
        }
        await db.SaveChangesAsync();
        Assert.Equal(105, await new NotificationRetentionService(db).PurgeAsync(default));
        db.ChangeTracker.Clear();
        await OrganizationalNoticeService.DiscoverDueAsync(db, due, default);
        await db.SaveChangesAsync();
        Assert.Equal(105, await db.NotificationOccurrences.CountAsync(row => row.Kind == OrganizationalNoticeContext.Kind));
        Assert.Equal(0, await db.UserNotifications.CountAsync());
    }

    private static async Task<SysUser[]> AddNoticeRecipientsAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, long personId)
    {
        var people = Enumerable.Range(1, 4).Select(index => new Person { EmployeeNumber = "OWNER-" + index,
            FirstName = "Responsable", LastName = index.ToString() }).ToArray();
        db.Persons.AddRange(people); await db.SaveChangesAsync();
        var users = new[] { new SysUser { Username = "notice-0", Email = "notice-0@example.invalid", PersonId = personId, IsActive = true } }
            .Concat(people.Select((person, index) => new SysUser { Username = "notice-" + (index + 1),
                Email = $"notice-{index + 1}@example.invalid", PersonId = person.Id, IsActive = true })).ToArray();
        db.SysUsers.AddRange(users); await db.SaveChangesAsync();
        var pairs = await db.OrganizationUnitPositions.Include(row => row.Position).Include(row => row.OrganizationUnit).OrderBy(row => row.Id).ToArrayAsync();
        var originalUnit = pairs[0].OrganizationUnit!;
        var secondUnit = new OrganizationUnit { Code = "NOTICE-DEST", Name = "Unidad destino", OrganizationUnitTypeId = originalUnit.OrganizationUnitTypeId,
            ResponsiblePersonId = people[2].Id };
        db.OrganizationUnits.Add(secondUnit); await db.SaveChangesAsync();
        originalUnit.ResponsiblePersonId = people[0].Id;
        pairs[0].Position!.ResponsiblePersonId = people[1].Id;
        pairs[1].Position!.ResponsiblePersonId = people[3].Id;
        pairs[1].OrganizationUnitId = secondUnit.Id;
        await db.SaveChangesAsync();
        return users;
    }

    private sealed class NoticeClock(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CoincidentOwnersReceiveOneCopyAndNewOwnerReceivesOnlyNewFacts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, assignment.PersonId);
        foreach (var unit in await db.OrganizationUnits.ToArrayAsync())
        {
            unit.ResponsiblePersonId = assignment.PersonId;
            unit.Name = new string('U', 100) + unit.Id;
        }
        foreach (var position in await db.Positions.ToArrayAsync())
        {
            position.ResponsiblePersonId = assignment.PersonId;
            position.Name = new string('P', 100) + position.Id;
        }
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        var service = Service(db, new NoticeClock(now));
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(assignment.PublicId,
            new(seed.Target, now, false, null, Convert.ToBase64String(assignment.RowVersion)))).Status);
        var rootId = await RunningAsync(db, ExecutionOperationTypes.Move);
        var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
        root.RequestedBySysUserId = users[0].Id;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(assignment.Id, rootId)).Status);
        var effective = await db.NotificationOccurrences.SingleAsync(row => row.Kind == OrganizationalNoticeContext.Kind);
        var receipt = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == effective.Id);
        Assert.True(receipt.ReceiptReason.Length <= 256);
        Assert.Equal(users[0].Id, receipt.RecipientSysUserId);
        foreach (var reason in new[] { "Solicitante", "Persona afectada", "Unidad de origen", "Posición de origen", "Unidad de destino", "Posición de destino" })
            Assert.Contains(reason, receipt.ReceiptReason);
        (await db.OrganizationUnits.SingleAsync(unit => unit.Code == "MOV-UNIT")).ResponsiblePersonId = users[1].PersonId;
        await db.SaveChangesAsync();
        var phase = await db.ExecutionQueueItems.SingleAsync(row => row.ParentExecutionQueueItemId == rootId);
        phase.Status = ExecutionQueueStatuses.Completed; phase.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Single(await db.UserNotifications.Where(row => row.RecipientSysUserId == users[1].Id).ToArrayAsync());
        Assert.Equal(1, await db.UserNotifications.CountAsync(row => row.NotificationOccurrenceId == effective.Id));
    }

    private sealed class NoticeActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de evento organizativo";
        public string CorrelationId => "eventos-organizativos";
        public string RequestPath => "/api/mynotifications";
        public string HttpMethod => "GET";
    }
}
