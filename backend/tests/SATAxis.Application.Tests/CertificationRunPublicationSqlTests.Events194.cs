using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationRunPublicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task CertificationExecutionEvents194FinishAtTheSealedPackageWithoutWaitingForHumanReview(bool recurring)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring, 1));
        await using var db = fixture.CreateContext();
        var service = CreateService(db, new EmptyCapture());
        if (recurring) await service.ExecuteRecurringAsync(campaignId, DateTimeOffset.UtcNow, 1, "Ejecución automática controlada");
        else await service.ExecuteAsync(campaignId, "Ejecución manual controlada");
        var run = await db.CertificationCampaignRuns.SingleAsync();
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal("Sealed", (await db.CertificationEvidencePackages.SingleAsync()).Status);
        var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.ResourceId == run.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessStarted");
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.NotNull(run.FinishedAt); Assert.Equal("Success", final.Severity);
        var owner = await db.SysUsers.SingleAsync();
        foreach (var fact in facts)
            Assert.Equal(owner.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessAttention").ToArrayAsync());
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "RegisteredRun" && x.ResourceId == run.PublicId));
    }
}
