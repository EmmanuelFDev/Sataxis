using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("InitialSchedule", false), InlineData("InitialSchedule", true)]
    [InlineData("PauseSchedule", false), InlineData("PauseSchedule", true)]
    [InlineData("Reprogram", false), InlineData("Reprogram", true)]
    public async Task CampaignEffectiveCommandNotifiesItsOwnApproverAndPreservesItsDefinitionUntilTheDecision(string operation, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, immediate: operation != "InitialSchedule"); var service = Service(db, seed.Requester);
        if (operation != "InitialSchedule")
        {
            Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId, InitialRecurrenceRequest(seed.Campaign, 10), default)).Status);
            await CompleteSetupScheduleAsync(db, seed.Campaign);
            await GovernPoliciesAsync(db, seed.Approver);
        }
        var original = await DecisionCampaignStateAsync(fixture, seed.Campaign.Id);
        var previousScope = seed.Campaign.ScopeJson; var previousRevision = seed.Campaign.RecurrenceRevision;
        var request = operation switch
        {
            "InitialSchedule" => await service.ScheduleDraftAsync(seed.Campaign.PublicId, InitialRecurrenceRequest(seed.Campaign, 10), default),
            "PauseSchedule" => await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default),
            _ => await service.ReprogramScheduledAsync(seed.Campaign.PublicId, RecurrenceRequest(seed.Campaign, 20), default)
        };
        Assert.Equal(UseCaseHttpStatus.Accepted, request.Status);
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(nameof(CertificationCampaign), task.EntityType);
        Assert.Equal(operation == "PauseSchedule" ? ExecutionOperationTypes.PauseSchedule : ExecutionOperationTypes.Schedule, task.OperationType);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, seed.Approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        Assert.Equal(original, await DecisionCampaignStateAsync(fixture, seed.Campaign.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId, new("Calendario revisado", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Conservar la definición", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext(); var saved = await verify.CertificationCampaigns.SingleAsync();
        var evidence = await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id); Assert.Equal(approve, evidence.AppliedAt.HasValue);
        Assert.Empty(await verify.CertificationCampaignRuns.ToArrayAsync());
        if (!approve) { Assert.Equal(original, await DecisionCampaignStateAsync(fixture, seed.Campaign.Id)); return; }
        Assert.Equal(operation == "PauseSchedule" ? CertificationCampaignRecurrenceStatuses.Paused : CertificationCampaignRecurrenceStatuses.Active, saved.RecurrenceStatus);
        if (operation == "Reprogram") { Assert.NotEqual(previousScope, saved.ScopeJson); Assert.Equal(previousRevision + 1, saved.RecurrenceRevision); }
        var applied = await DecisionCampaignStateAsync(fixture, seed.Campaign.Id); var version = saved.RowVersion.ToArray(); var audits = await verify.AuditLogs.CountAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        Assert.Equal(applied, await DecisionCampaignStateAsync(fixture, seed.Campaign.Id));
        await using var replay = fixture.CreateContext(); Assert.Equal(version, (await replay.CertificationCampaigns.SingleAsync()).RowVersion);
        Assert.Equal(audits, await replay.AuditLogs.CountAsync()); Assert.Equal(evidence.AppliedAt, (await replay.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    private static async Task<string> DecisionCampaignStateAsync(PartialUpdateSqlFixture fixture, long id)
    {
        await using var db = fixture.CreateContext(); var row = await db.CertificationCampaigns.SingleAsync(x => x.Id == id);
        return JsonSerializer.Serialize(new { row.Name, row.Description, row.ScopeJson, row.Status, row.Schedule,
            row.RecurrenceStatus, row.RecurrenceRevision, row.IsDeleted });
    }
}
