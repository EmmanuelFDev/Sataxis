using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReprogrammingAPausedRecurrenceWaitsForBothIndependentFlowsAndRejectingEitherPreservesItsDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true); var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId, InitialRecurrenceRequest(seed.Campaign, 10), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        var original = seed.Campaign.ScopeJson; var revision = seed.Campaign.RecurrenceRevision;
        await GovernPoliciesAsync(db, seed.Approver);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ReprogramScheduledAsync(seed.Campaign.PublicId, RecurrenceRequest(seed.Campaign, 20), default)).Status);
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync(); var workflows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, workflows.Length);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Paused, seed.Campaign.RecurrenceStatus); Assert.Equal(original, seed.Campaign.ScopeJson);
        await ApproveAsync(db, seed.Approver, task, workflows[0].PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("Revisar la activación", workflows[1].PublicId))).Status);
        var unchanged = await db.CertificationCampaigns.SingleAsync(); Assert.Equal(original, unchanged.ScopeJson); Assert.Equal(revision, unchanged.RecurrenceRevision);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Paused, unchanged.RecurrenceStatus);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ReprogramScheduledAsync(unchanged.PublicId, RecurrenceRequest(unchanged, 30), default)).Status);
        var next = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        var nextFlows = await db.ApprovalWorkflows.Where(x => x.SourceId == next.PublicId).OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, nextFlows.Length);
        foreach (var flow in nextFlows) await ApproveAsync(db, seed.Approver, next, flow.PublicId);
        next.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(next.Id);
        await using var verify = fixture.CreateContext(); var changed = await verify.CertificationCampaigns.SingleAsync();
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, changed.RecurrenceStatus); Assert.Equal(revision + 1, changed.RecurrenceRevision);
        Assert.NotEqual(original, changed.ScopeJson); Assert.Empty(await verify.ExecutionQueueItems.Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == next.Id)).AppliedAt);
    }

    private static JsonElement ControlRequest(CertificationCampaign campaign) => JsonSerializer.SerializeToElement(new
    { reason = "Control de recurrencia de prueba", rowVersion = Convert.ToBase64String(campaign.RowVersion) });

    private static JsonElement InitialRecurrenceRequest(CertificationCampaign campaign, int days)
    {
        return RecurrenceRequest(campaign, days);
    }

    private static JsonElement RecurrenceRequest(CertificationCampaign campaign, int days)
    {
        var start = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(days), DateTimeKind.Unspecified);
        return JsonSerializer.SerializeToElement(new PutCertificationCampaignScheduleRequest
        {
            RowVersion = campaign.RowVersion.ToArray(), Reason = "Calendario de prueba", StartAt = null,
            RecurrenceFrequency = CertificationRecurrenceFrequencies.Monthly, RecurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
            RecurrenceDayOfMonth = start.Day, RecurrenceMonthInterval = 1, RecurrenceStartLocal = start.ToString("yyyy-MM-ddTHH:mm"),
            RecurrenceEndLocalDate = start.AddYears(1).ToString("yyyy-MM-dd"), RecurrenceMaxOccurrences = 6
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static async Task GovernPoliciesAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, SysUser approver)
    {
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
        {
            policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 1;
            policy.ApprovalLevels = [new() { UserId = approver.PublicId }];
        }
        await db.SaveChangesAsync();
    }
}
