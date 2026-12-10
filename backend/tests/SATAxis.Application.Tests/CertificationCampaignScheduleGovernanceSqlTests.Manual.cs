using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedManualExecutionContinuesAfterGovernedAgendaControls()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId,
            InitialRecurrenceRequest(seed.Campaign, 10), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.Schedule);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.PauseRecurrenceAsync(seed.Campaign.PublicId,
            ControlRequest(seed.Campaign), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.PauseSchedule);

        var pausedAgenda = Agenda(seed.Campaign);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ExecuteManuallyAsync(seed.Campaign.PublicId, "Ejecutar revisión manual de prueba")).Status);
        await ApplyLastAsync(ExecutionOperationTypes.RunManually);
        Assert.Equal(pausedAgenda, Agenda(seed.Campaign));
        var execution = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "CertificationManualAdditional");
        execution.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();

        // También se debe conservar el contrato al volver desde una ejecución adicional a la agenda.
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ResumeRecurrenceAsync(seed.Campaign.PublicId,
            ControlRequest(seed.Campaign), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.ResumeSchedule);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.CancelRecurrenceAsync(seed.Campaign.PublicId,
            ControlRequest(seed.Campaign), default)).Status);
        await ApplyLastAsync(ExecutionOperationTypes.CancelSchedule);
        var cancelledAgenda = Agenda(seed.Campaign);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ExecuteManuallyAsync(seed.Campaign.PublicId, "Ejecutar revisión manual de prueba")).Status);
        var pending = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == pending.PublicId).ToArrayAsync());
        Assert.Equal(ExecutionQueueStatuses.Paused, pending.Status);
        Assert.Equal(cancelledAgenda, Agenda(seed.Campaign));
        await ApplyLastAsync(ExecutionOperationTypes.RunManually);
        Assert.Equal(cancelledAgenda, Agenda(seed.Campaign));

        async Task ApplyLastAsync(string operation)
        {
            var task = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
            Assert.Equal(operation, task.OperationType);
            await ApproveAsync(db, seed.Approver, task);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
            await db.Entry(task).ReloadAsync(); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
    }

    [LiveSqlServerTheory]
    [InlineData("Once"), InlineData("Active"), InlineData("Paused"), InlineData("Cancelled"), InlineData("OnceCompletedWhilePending")]
    [Trait("Category", "LiveConnector")]
    public async Task AdditionalManualExecutionHasItsOwnApprovalAndPreservesTheExistingAgenda(string state)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true);
        var service = Service(db, seed.Requester);
        var once = state.StartsWith("Once", StringComparison.Ordinal);
        var initial = once ? JsonSerializer.SerializeToElement(new
        { startAt = DateTimeOffset.UtcNow.AddDays(3), rowVersion = Convert.ToBase64String(seed.Campaign.RowVersion), reason = "Programar ejecución de prueba" })
            : InitialRecurrenceRequest(seed.Campaign, 10);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId, initial, default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        if (state is "Paused" or "Cancelled")
        {
            var control = state == "Paused"
                ? await service.PauseRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default)
                : await service.CancelRecurrenceAsync(seed.Campaign.PublicId, ControlRequest(seed.Campaign), default);
            Assert.Equal(UseCaseHttpStatus.Accepted, control.Status);
            await CompleteSetupScheduleAsync(db, seed.Campaign);
        }
        var before = Agenda(seed.Campaign);
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.RunManually);
        policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 1;
        policy.ApprovalLevels = [new() { UserId = seed.Approver.PublicId }]; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ExecuteManuallyAsync(seed.Campaign.PublicId, "Ejecutar revisión manual de prueba")).Status);
        Assert.Equal(before, Agenda(seed.Campaign));
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.RequestSource == "CertificationManualAdditional").ToArrayAsync());
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync();
        Assert.Equal(ExecutionOperationTypes.RunManually, task.OperationType);
        var detail = await new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new Actor(seed.Approver)).GetByIdAsync(task.PublicId);
        var change = Assert.Single(detail!.ChangeContext!.Changes);
        Assert.Equal("Ejecución manual adicional", change.Field);
        Assert.NotEqual(change.Before, change.After);
        if (state == "OnceCompletedWhilePending")
        {
            // Una ejecución de la agenda avanzó mientras la solicitud manual esperaba su decisión.
            seed.Campaign.Status = CertificationCampaignStatuses.PendingVerification;
            seed.Campaign.StartDate = DateTimeOffset.UtcNow;
            seed.Campaign.LastExecutedAt = DateTimeOffset.UtcNow;
            var scheduled = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == CertificationCampaignQueueJobTypes.Execute);
            scheduled.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            before = Agenda(seed.Campaign);
        }
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await ApproveAsync(db, seed.Approver, task, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext();
        Assert.Equal(before, Agenda(await verify.CertificationCampaigns.SingleAsync()));
        var execution = await verify.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "CertificationManualAdditional");
        using var payload = JsonDocument.Parse(execution.PayloadJson);
        Assert.True(payload.RootElement.GetProperty("manualAdditional").GetBoolean());
        Assert.Equal(seed.Requester.Id, execution.RequestedBySysUserId);
        var audit = await verify.AuditLogs.SingleAsync(x => x.Action == "CertificationCampaignManualExecution");
        Assert.Equal("Ejecutar revisión manual de prueba", audit.Justification);
        using var reasonContext = JsonDocument.Parse(audit.OperationReasonContextJson);
        Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
        Assert.Equal(once ? 2 : 1,
            await verify.ExecutionQueueItems.CountAsync(x => x.JobType == CertificationCampaignQueueJobTypes.Execute));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualApprovalDoesNotAuthorizeAChangedCampaignDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, immediate: true);
        var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await service.ScheduleDraftAsync(seed.Campaign.PublicId,
            JsonSerializer.SerializeToElement(new { startAt = DateTimeOffset.UtcNow.AddDays(3),
                rowVersion = Convert.ToBase64String(seed.Campaign.RowVersion), reason = "Programar ejecución de prueba" }), default)).Status);
        await CompleteSetupScheduleAsync(db, seed.Campaign);
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.RunManually);
        policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 1;
        policy.ApprovalLevels = [new() { UserId = seed.Approver.PublicId }]; await db.SaveChangesAsync();
        await service.ExecuteManuallyAsync(seed.Campaign.PublicId, "Ejecutar revisión manual de prueba");
        var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).OrderBy(x => x.Id).LastAsync();
        await ApproveAsync(db, seed.Approver, task);
        seed.Campaign.Name = "Otra definición";
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id));
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.RequestSource == "CertificationManualAdditional").ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    private static string Agenda(CertificationCampaign campaign) => JsonSerializer.Serialize(new
    {
        campaign.Status, campaign.StartDate, campaign.EndDate, campaign.Schedule, campaign.RecurrenceStatus,
        campaign.RecurrenceRevision, campaign.NextOccurrenceAt, campaign.RecurrenceGeneratedOccurrences,
        campaign.RecurrenceMaxOccurrences, campaign.ScopeJson
    });
}
