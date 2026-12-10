using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecurrenceControlsAndUnchangedReprogrammingKeepIndependentIntentAndDoNotCreateExtraPolicies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true); var service = Service(db, seed.Requester);
        var originalRequest = InitialRecurrenceRequest(seed.Campaign, 10);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId, originalRequest, default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        await GovernPoliciesAsync(db, seed.Approver);
        var same = JsonNode.Parse(originalRequest.GetRawText())!.AsObject();
        same["rowVersion"] = Convert.ToBase64String(seed.Campaign.RowVersion); same["reason"] = "Reactivar la misma definición";
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ReprogramScheduledAsync(seed.Campaign.PublicId, JsonSerializer.SerializeToElement(same), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.ResumeSchedule, CertificationCampaignRecurrenceStatuses.Paused);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.PauseSchedule, CertificationCampaignRecurrenceStatuses.Active);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ResumeRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        var resumption = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        await ApproveAsync(db, seed.Approver, resumption); resumption.Status = ExecutionQueueStatuses.Running;
        seed.Requester.IsActive = false; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(resumption.Id));
        seed = seed with { Campaign = await db.CertificationCampaigns.SingleAsync(x => x.Id == seed.Campaign.Id),
            Requester = await db.SysUsers.SingleAsync(x => x.Id == seed.Requester.Id) };
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Paused, seed.Campaign.RecurrenceStatus);
        seed.Requester.IsActive = true; await db.SaveChangesAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(resumption.Id);
        resumption = await db.ExecutionQueueItems.SingleAsync(x => x.Id == resumption.Id); resumption.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.CancelRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        var rejected = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new Actor(seed.Approver))
            .RejectAsync(rejected.PublicId, new("Conservar la recurrencia"))).Status);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, seed.Campaign.RecurrenceStatus);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.CancelRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.CancelSchedule, CertificationCampaignRecurrenceStatuses.Active);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Cancelled, seed.Campaign.RecurrenceStatus);
        Assert.Empty(await db.CertificationCampaignRuns.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());

        async Task ApplyLastAsync(string operation, string stateBefore)
        {
            Assert.Equal(stateBefore, seed.Campaign.RecurrenceStatus);
            var task = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
            Assert.Equal(operation, task.OperationType);
            Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
            await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
            await db.Entry(task).ReloadAsync(); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
    }
}
