using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeDeliversApprovalAndOutcomeThroughSmtpOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var pendingSmtp = new BusinessEmailDeliveryTests.TestSmtp("250");
        await using var outcomeSmtp = new BusinessEmailDeliveryTests.TestSmtp("250");
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        await BusinessEmailDeliveryTests.ConfigureAsync(db, pendingSmtp.Port);

        var created = await Service(db, data).CreateLocalAsync(new(null, "SMTP-P200", "Ventas prueba SMTP", "", "Active",
            "Verificar entrega de la aprobación local"), Guid.NewGuid(), default);
        var proposal = Assert.IsType<BusinessProcessResponse>(created.Value).GovernedTask!;
        Assert.Equal("PendingApproval", proposal.ApplicationStatus);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == proposal.Id);
        var pending = Assert.Single(await db.Notifications.AsNoTracking().ToArrayAsync());
        Assert.Equal(EmailNotificationTypes.ApprovalRequested, pending.EmailType);
        Assert.Equal(data.Approver.Id, pending.RecipientSysUserId);
        await DeliverAsync(pending, pendingSmtp, data.Approver.Email);

        var smtpPort = await db.SystemParameters.SingleAsync(x => x.Key == "MailSmtpPort");
        smtpPort.Value = outcomeSmtp.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await db.SaveChangesAsync();
        await using (var approveDb = fixture.CreateContext())
        {
            var approver = new AccessChangeTaskApplicationService(approveDb, new Actor(data.Approver),
                audit: PartialUpdateSqlFixture.Audit(approveDb));
            var response = await approver.ApproveAsync(proposal.Id, new("Aprobado para la prueba SMTP", flow.PublicId));
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        }

        var finalNotices = await db.Notifications.AsNoTracking().Where(x => x.Status == "Pending")
            .OrderBy(x => x.ExecutionQueueItemId).ToArrayAsync();
        var level = Assert.Single(finalNotices, x => x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted);
        var outcome = Assert.Single(finalNotices, x => x.EmailType == EmailNotificationTypes.RequestApproved);
        Assert.Equal(2, finalNotices.Length);
        Assert.Equal(data.Approver.Id, level.RecipientSysUserId);
        Assert.Equal(data.Requester.Id, outcome.RecipientSysUserId);
        foreach (var notice in finalNotices)
            await DeliverAsync(notice, outcomeSmtp, notice.Id == level.Id ? data.Approver.Email : data.Requester.Email);
        Assert.Equal(2, outcomeSmtp.Messages);
        Assert.Equal(1, await db.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.All(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync(), x =>
            Assert.Equal(ExecutionQueueTypes.Notification, x.JobType));

        async Task DeliverAsync(Notification notification, BusinessEmailDeliveryTests.TestSmtp smtp, string recipient)
        {
            await using var deliveryDb = fixture.CreateContext();
            var queue = new ExecutionQueueService(deliveryDb);
            var claimed = Assert.IsType<ExecutionQueueItemDto>(
                await queue.ClaimNextAsync("smtp-pendiente-200", TimeSpan.FromMinutes(2)));
            Assert.Equal(notification.ExecutionQueueItemId, claimed.Id);
            var processor = new NotificationJobProcessor(deliveryDb, new BusinessEmailDeliveryTests.Secrets());
            var delivery = new NotificationJobRequest("Email", "", "", "", "", null, null,
                new Dictionary<string, string>(), notification.PublicId, claimed.LockedByWorkerName, claimed.PublicId, claimed.Attempts);

            var previousMessages = smtp.Messages;
            var envelopeOffset = smtp.Envelope.Length;
            Assert.Equal("Sent", (await processor.ProcessAsync(delivery)).Status);
            Assert.Equal("Sent", (await processor.ProcessAsync(delivery)).Status);
            Assert.Equal(previousMessages + 1, smtp.Messages);
            Assert.Contains(recipient, smtp.Envelope[envelopeOffset..]);
            Assert.DoesNotContain("fallback@example.test", smtp.Envelope[envelopeOffset..]);
            var context = NotificationEmailPreparation.ReadContext(notification);
            Assert.Equal(proposal.Id, context.SourceId);
            Assert.NotNull(context.OccurrenceId);
            var content = System.Net.WebUtility.HtmlDecode(notification.Body);
            Assert.Contains("https://sataxis.example/notifications/open?", content);
            Assert.Contains($"sourceId={proposal.Id:D}", content);
            Assert.Contains($"occurrenceId={context.OccurrenceId:D}", content);
            Assert.DoesNotContain("{detailUrl}", notification.Body);
            Assert.Equal("Accepted", (await deliveryDb.Notifications.AsNoTracking()
                .SingleAsync(x => x.PublicId == notification.PublicId)).LastAttemptOutcome);
            var completed = await queue.CompleteOwnedByInternalIdAsync(claimed.Id, claimed.LockedByWorkerName,
                new(true) { ExpectedAttempt = claimed.Attempts });
            Assert.Equal(ExecutionQueueStatuses.Completed, completed?.Status);
        }
    }
}
