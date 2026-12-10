using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessEmailFactsTests
{
    [Theory, InlineData(true, 2), InlineData(false, 1)]
    public async Task EvaluationUsesRequesterOnlyForManualAndCanMailAnOwnerWithoutAUser(bool manual, int count)
    {
        await using var db = BusinessEmailDeliveryTests.CreateDb(); await BusinessEmailDeliveryTests.ConfigureAsync(db, 1);
        var owner = new Person { FirstName = "María", LastName = "Pérez", Email = "owner@example.test" };
        var requester = new SysUser { Username = "requester", Email = "requester@example.test", IsActive = true };
        var campaign = new CertificationCampaign { Name = "Evaluación de prueba" };
        using (new NotificationPublicationScope()) { db.Persons.Add(owner); db.SysUsers.Add(requester); db.CertificationCampaigns.Add(campaign); await db.SaveChangesAsync(); }
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CER-0001", OwnerPersonIdSnapshot = owner.Id,
            RequestedBySysUserIdSnapshot = manual ? requester.Id : null, Status = CertificationCampaignRunStatuses.PendingVerification,
            TotalItems = 3, EvaluatedCount = 2, NotEvaluableCount = 1, FinishedAt = DateTimeOffset.UtcNow };
        using (new NotificationPublicationScope()) { db.CertificationCampaignRuns.Add(run); await db.SaveChangesAsync(); }
        var occurrence = new NotificationOccurrence { EventKey = $"registered-run:{run.PublicId:D}:result", Kind = "ProcessResult", SourceType = "RegisteredRun",
            SourceId = run.PublicId, ResourceId = run.PublicId, ResourceType = nameof(CertificationCampaignRun), Reference = run.RunNumber };
        await NotificationEmailPreparation.FromOccurrenceAsync(db, occurrence, [], default); await db.SaveChangesAsync();
        var messages = await db.Notifications.ToListAsync(); Assert.Equal(count, messages.Count);
        Assert.Contains(messages, x => x.RecipientPersonId == owner.Id && x.RecipientSysUserId is null && x.RecipientEmail == owner.Email);
        Assert.All(messages, x => { Assert.Contains("advertencias", x.Body); Assert.Contains("occurrenceId=" + occurrence.PublicId.ToString("D"), x.Body); });
        occurrence.EventKey = $"registered-run:{run.PublicId:D}:verified:123";
        await NotificationEmailPreparation.FromOccurrenceAsync(db, occurrence, [], default); await db.SaveChangesAsync();
        Assert.Equal(count, await db.Notifications.CountAsync());
    }

    [Theory, InlineData(ReportExportPurposes.Report, 1), InlineData(ReportExportPurposes.CertificationPdf, 1), InlineData(ReportExportPurposes.List, 0)]
    public async Task ExportCompletionHonorsPurposeAndDoesNotMailListExports(string purpose, int expected)
    {
        await using var db = BusinessEmailDeliveryTests.CreateDb(); await BusinessEmailDeliveryTests.ConfigureAsync(db, 1);
        var requester = new SysUser { Username = "requester", Email = "requester@example.test", IsActive = true };
        db.SysUsers.Add(requester); await db.SaveChangesAsync();
        var run = new ReportRun { RunNumber = "RPT-001", ReportCode = "AUD_ACTIVITY", ExportPurpose = purpose, Status = "Completed",
            CompletedAt = DateTimeOffset.UtcNow, Format = "PDF", ExportRequestedBySysUserPublicId = requester.PublicId, Content = "archivo" };
        using (new NotificationPublicationScope()) { db.ReportRuns.Add(run); await db.SaveChangesAsync(); }
        var occurrence = new NotificationOccurrence { EventKey = "result:" + run.PublicId, Kind = "ProcessResult", SourceType = "Execution",
            SourceId = Guid.NewGuid(), ResourceType = nameof(ReportRun), ResourceId = run.PublicId };
        await NotificationEmailPreparation.FromOccurrenceAsync(db, occurrence, [], default); await db.SaveChangesAsync();
        Assert.Equal(expected, await db.Notifications.CountAsync());
        await NotificationEmailPreparation.FromOccurrenceAsync(db, occurrence, [], default); await db.SaveChangesAsync();
        Assert.Equal(expected, await db.Notifications.CountAsync()); Assert.Equal("Completed", run.Status); Assert.Equal("archivo", run.Content);
    }
}
