using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task FinalizingDraftRequiresOnlyTheScheduleDecision(bool rejectActivation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        db.Add(new ActionGovernancePolicy { Code = "CREAR", Name = "Crear Campaña", EntityType = nameof(CertificationCampaign),
            OperationType = ExecutionOperationTypes.Create, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync();
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        var service = Service(db, seed.Requester);
        var start = DateTimeOffset.UtcNow.AddDays(3);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await service.ScheduleDraftAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new { startAt = start, rowVersion = Convert.ToBase64String(seed.Campaign.RowVersion) }), default)).Status);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new { startAt = start, rowVersion = Convert.ToBase64String(seed.Campaign.RowVersion), reason = "Finalizar campaña de prueba" }), default)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync();
        var activate = Assert.Single(flows);
        Assert.EndsWith(ExecutionOperationTypes.Schedule, activate.OperationType, StringComparison.Ordinal);
        Assert.Equal(CertificationCampaignStatuses.Draft, seed.Campaign.Status);
        Assert.Null(seed.Campaign.StartDate);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        if (rejectActivation)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver))
                .RejectAsync(task.PublicId, new("No activar", activate.PublicId))).Status);
            Assert.Equal(CertificationCampaignStatuses.Draft, (await db.CertificationCampaigns.SingleAsync()).Status);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
            return;
        }
        await ApproveAsync(db, seed.Approver, task, activate.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        Assert.Equal(1, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal(start, (await db.CertificationCampaigns.SingleAsync()).StartDate);
        Assert.Single(await db.ExecutionQueueItems.Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());
    }
}
