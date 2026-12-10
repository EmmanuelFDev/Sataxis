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
    [InlineData("Report", true), InlineData("Certification", false), InlineData("Certification", true)]
    public async Task CancellationEvent194UsesItsOnlyFinalBeforeOrAfterStartingAndNeverPublishesSuccess(string kind, bool started)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "CANCEL194", Name = "Certificación privada", OwnerPersonId = actors.Owner.PersonId };
        var report = new ReportRun { RunNumber = "RPT-CANCEL-ACT194", Status = "Pending", Format = "CSV" };
        setup.AddRange(campaign, report); await setup.SaveChangesAsync();
        var actor = new GovernanceActor(actors.Requester);
        await using var db = new SataxisDbContext(fixture.Options, actor); var queue = new ExecutionQueueService(db, actor);
        var job = await queue.EnqueueAsync(new(kind == "Report" ? ExecutionQueueTypes.ReportGeneration : CertificationCampaignQueueJobTypes.Execute,
            kind == "Report" ? ExecutionQueueNames.Reports : ExecutionQueueNames.Certification,
            JsonSerializer.Serialize(kind == "Report" ? new { reportId = report.PublicId } : (object)new { campaignId = campaign.PublicId }),
            EntityType: kind == "Report" ? nameof(ReportRun) : nameof(CertificationCampaign), InternalEntityId: kind == "Report" ? report.Id : campaign.Id, MaxAttempts: 1));
        if (kind == "Report")
        {
            var stored = await db.ReportRuns.SingleAsync(x => x.Id == report.Id);
            stored.ExportQueueItemPublicId = job.PublicId; await db.SaveChangesAsync();
        }
        if (started)
        {
            Assert.Equal(job.Id, (await queue.ClaimNextAsync("cancel194", TimeSpan.FromMinutes(5)))!.Id);
            if (kind == "Certification")
            {
                var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-CANCEL-ACT194",
                    Status = CertificationCampaignRunStatuses.Running, OwnerPersonIdSnapshot = actors.Owner.PersonId };
                db.Add(run); await db.SaveChangesAsync();
                db.Add(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                    Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = job.PublicId }) });
                await db.SaveChangesAsync();
            }
        }
        await queue.CancelAsync(job.PublicId, "Detener la operación");
        if (started)
            Assert.Equal("Cancelled", (await queue.CompleteOwnedByInternalIdAsync(job.Id, "cancel194", new(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED")))!.Status);
        await queue.CancelAsync(job.PublicId, "Cancelación repetida");
        var facts = await db.NotificationOccurrences.Where(x => x.ExecutionId == job.PublicId && x.EventKey.StartsWith("independent-process:")).ToArrayAsync();
        Assert.Equal(started ? 2 : 1, facts.Length);
        Assert.Equal(started ? 1 : 0, facts.Count(x => x.Kind == "ProcessStarted"));
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult"); Assert.Equal("Warning", final.Severity); Assert.Contains("cancelad", final.Title.ToLowerInvariant());
        foreach (var fact in facts)
            Assert.Equal((kind == "Report" ? new[] { actors.Requester.Id } : new[] { actors.Requester.Id, actors.Owner.Id }).Order(),
                await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        if (kind == "Report")
        {
            var stored = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == report.Id);
            Assert.Equal("Cancelled", stored.Status); Assert.Empty(stored.Content);
        }
        else if (started) Assert.Equal(CertificationCampaignRunStatuses.Cancelled, (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).Status);
        else Assert.Empty(await db.CertificationCampaignRuns.ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessAttention").ToArrayAsync());
    }
}
