using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Warning"), InlineData("Error"), InlineData("Waiting")]
    public async Task CertificationRetryResultEvent194UsesOnlyItsNewRunAndWaitsForItsTerminalEvidence(string outcome)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "REINTENTO194", Name = "Campaña del reintento", OwnerPersonId = actors.Owner.PersonId };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var original = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-ORIGINAL194",
            Status = CertificationCampaignRunStatuses.PendingVerification, FinishedAt = DateTimeOffset.UtcNow.AddDays(-1),
            UnavailableEvidenceSourceCount = 1, OwnerPersonIdSnapshot = actors.Owner.PersonId };
        setup.Add(original); await setup.SaveChangesAsync();
        var actor = new GovernanceActor(actors.Requester);
        await using var db = new SataxisDbContext(fixture.Options, actor); var queue = new ExecutionQueueService(db, actor);
        var job = await queue.EnqueueAsync(new(CertificationCampaignQueueJobTypes.RetryFailedSources, ExecutionQueueNames.Certification,
            JsonSerializer.Serialize(new { runId = original.PublicId }), EntityType: nameof(CertificationCampaignRun), MaxAttempts: 1));
        Assert.Equal(job.Id, (await queue.ClaimNextAsync("resultado-reintento194", TimeSpan.FromMinutes(5)))!.Id);
        var latest = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-NUEVA194",
            RetryOfCertificationCampaignRunId = original.Id, OwnerPersonIdSnapshot = actors.Owner.PersonId,
            Status = outcome == "Waiting" ? CertificationCampaignRunStatuses.Running : outcome == "Error" ? CertificationCampaignRunStatuses.Failed : CertificationCampaignRunStatuses.PendingVerification,
            FinishedAt = outcome == "Waiting" ? null : DateTimeOffset.UtcNow, UnavailableEvidenceSourceCount = outcome == "Warning" ? 2 : 0 };
        var unrelated = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-AJENA194",
            Status = CertificationCampaignRunStatuses.PendingVerification, FinishedAt = DateTimeOffset.UtcNow, OwnerPersonIdSnapshot = actors.Owner.PersonId };
        db.AddRange(latest, unrelated); await db.SaveChangesAsync();
        db.AddRange(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = latest.Id,
                Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = job.PublicId }) },
            new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = unrelated.Id,
                Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = Guid.NewGuid(), note = job.PublicId }) });
        await db.SaveChangesAsync();
        await queue.CompleteOwnedByInternalIdAsync(job.Id, "resultado-reintento194", new(true));
        if (outcome == "Waiting")
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == job.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
            latest.Status = CertificationCampaignRunStatuses.PendingVerification; latest.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var facts = await db.NotificationOccurrences.Where(x => x.SourceId == job.PublicId && x.SourceType == "Execution").ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Equal(original.PublicId, Assert.Single(facts, x => x.Kind == "ProcessStarted").ResourceId);
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(latest.PublicId, final.ResourceId); Assert.Equal(outcome == "Waiting" ? "Success" : outcome, final.Severity);
        Assert.DoesNotContain(unrelated.PublicId.ToString(), final.Summary);
        foreach (var fact in facts)
            Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.Order(), await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id)
                .Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        await db.SaveChangesAsync(); Assert.Equal(2, await db.NotificationOccurrences.CountAsync(x => x.SourceId == job.PublicId));
        var preserved = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(x => x.Id == original.Id);
        Assert.Equal(1, preserved.UnavailableEvidenceSourceCount); Assert.Equal(original.RowVersion, preserved.RowVersion);
    }
}
