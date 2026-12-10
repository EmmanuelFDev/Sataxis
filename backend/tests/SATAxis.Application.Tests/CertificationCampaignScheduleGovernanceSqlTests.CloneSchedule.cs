using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task CampaignCopyUsesOnlyTheAppliedOneTimeScheduleAfterAnIndependentDecision(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true);
        var initial = new DateTimeOffset(DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(10).AddHours(23).AddMinutes(30),
            DateTimeKind.Unspecified), TimeSpan.FromHours(-3));
        var replacement = initial.AddDays(1);
        seed.Campaign.ScopeJson = JsonSerializer.Serialize(new { scopeType = "Person", primaryScopeType = "Person",
            personIds = new[] { seed.Owner.PublicId }, executionMode = "ScheduleOnce", startAt = initial.AddDays(-1) });
        await db.SaveChangesAsync(); var originalScope = seed.Campaign.ScopeJson;
        var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new { startAt = initial, rowVersion = seed.Campaign.RowVersion, reason = "Programar copia de prueba" }), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        await AssertCloneScheduleAsync(fixture, seed, "ScheduleOnce", initial);
        await GovernPoliciesAsync(db, seed.Approver);
        var proposal = await service.ReprogramScheduledAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new PutCertificationCampaignScheduleRequest
            { StartAt = replacement.ToString("O", CultureInfo.InvariantCulture), Reason = "Corregir la agenda", RowVersion = seed.Campaign.RowVersion },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)), default);
        Assert.True(proposal.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(proposal.Value));
        await using (var pending = fixture.CreateContext())
            Assert.Equal(initial, (await pending.CertificationCampaigns.SingleAsync()).StartDate);
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve
            ? await decisions.ApproveAsync(task.PublicId, new("Agenda revisada", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Conservar la agenda", flow.PublicId))).Status);
        if (approve)
        {
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
            await db.Entry(task).ReloadAsync(); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        await AssertCloneScheduleAsync(fixture, seed, "ScheduleOnce", approve ? replacement : initial);
        await using var verify = fixture.CreateContext(); var saved = await verify.CertificationCampaigns.SingleAsync();
        Assert.Equal(originalScope, saved.ScopeJson);
        Assert.Empty(await verify.CertificationCampaignRuns.ToArrayAsync());
        saved.Status = CertificationCampaignStatuses.Cancelled; await verify.SaveChangesAsync();
        await AssertCloneScheduleAsync(fixture, seed, "ScheduleOnce", approve ? replacement : initial);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CampaignCopyPreservesDraftAndRecurrenceDefinitionsWithoutConfusingTheirNextExecution()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true);
        var draftStart = DateTimeOffset.UtcNow.AddDays(10);
        seed.Campaign.ScopeJson = JsonSerializer.Serialize(new { scopeType = "Person", primaryScopeType = "Person",
            personIds = new[] { seed.Owner.PublicId }, executionMode = "ScheduleOnce", startAt = draftStart });
        await db.SaveChangesAsync();
        await AssertCloneScheduleAsync(fixture, seed, "ScheduleOnce", draftStart);

        seed.Campaign.Schedule = "RunNow"; seed.Campaign.Status = CertificationCampaignStatuses.Completed;
        seed.Campaign.StartDate = draftStart.AddDays(1); await db.SaveChangesAsync();
        await AssertCloneScheduleAsync(fixture, seed, "RunNow", draftStart);

        var definitionStart = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(20).AddHours(9), DateTimeKind.Unspecified);
        seed.Campaign.Schedule = "0 9 * * *";
        seed.Campaign.RecurrenceFrequency = CertificationRecurrenceFrequencies.Daily;
        seed.Campaign.RecurrenceStartLocal = definitionStart;
        seed.Campaign.StartDate = draftStart.AddDays(40);
        seed.Campaign.ScopeJson = JsonSerializer.Serialize(new { scopeType = "Person", primaryScopeType = "Person",
            personIds = new[] { seed.Owner.PublicId }, executionMode = "Recurring", recurrenceFrequency = "Daily",
            recurrenceStartLocal = definitionStart.ToString("yyyy-MM-ddTHH:mm") });
        await db.SaveChangesAsync();
        await using var read = fixture.CreateContext();
        var copy = await ReadCloneAsync(read, seed);
        Assert.Equal("Recurring", copy.GetProperty("executionMode").GetString());
        Assert.Equal(definitionStart.ToString("yyyy-MM-ddTHH:mm"), copy.GetProperty("recurrenceStartLocal").GetString());
        Assert.Equal(JsonValueKind.Null, copy.GetProperty("startAt").ValueKind);
    }

    private static async Task AssertCloneScheduleAsync(PartialUpdateSqlFixture fixture, Seed seed, string mode, DateTimeOffset expected)
    {
        await using var db = fixture.CreateContext();
        var source = await db.CertificationCampaigns.SingleAsync(); var version = source.RowVersion.ToArray();
        var events = await db.CertificationCampaignEvents.CountAsync(); var queue = await db.ExecutionQueueItems.CountAsync();
        var copy = await ReadCloneAsync(db, seed);
        Assert.Equal(mode, copy.GetProperty("executionMode").GetString());
        Assert.Equal(expected, copy.GetProperty("startAt").GetDateTimeOffset());
        await db.Entry(source).ReloadAsync(); Assert.Equal(version, source.RowVersion);
        Assert.Equal(events, await db.CertificationCampaignEvents.CountAsync());
        Assert.Equal(queue, await db.ExecutionQueueItems.CountAsync());
    }

    private static async Task<JsonElement> ReadCloneAsync(SataxisDbContext db, Seed seed)
    {
        var actor = new Actor(seed.Requester);
        var service = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), new AgileGovernanceStore(db),
            new ExecutionQueueService(db, actor), new CertificationScopeResolver(db, new EnterpriseLookupService(db)),
            new EffectiveAccessCalculationService(db), actor, PartialUpdateSqlFixture.Audit(db));
        var result = await service.GetCampaignForCloneAsync(seed.Campaign.PublicId, default);
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        return JsonSerializer.SerializeToElement(result.Value).GetProperty("campaign");
    }
}
