using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task RejectedFormalCreationRemainsACreationAndCannotBypassItsPolicy(bool position)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var (requester, approver) = await ActorsAsync(db); var entityType = position ? nameof(Position) : nameof(LaborRole);
        db.AddRange(Policy(entityType, ExecutionOperationTypes.Create, approver), new ActionGovernancePolicy { Code = "EDITAR", Name = "Edición inmediata",
            EntityType = entityType, OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync(); var actor = new Actor(requester); var models = Models(db, actor);
        var labor = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), new AccessImpactPopulationQuery(db), null!);
        var id = position ? (await models.SaveAsync(null, new("ALTA", "Pendiente", "", "Medium", "Active", [], null, "Alta solicitada"))).Id
            : (await labor.SaveAsync(null, new("ALTA", "Pendiente", "", "Medium", "Active", [], [], null, "Alta solicitada"))).Id;
        var first = await db.ExecutionQueueItems.SingleAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(first.PublicId, new("Corregir el alta"))).Status);
        db.ChangeTracker.Clear();
        if (position)
        {
            // Posición retira su reserva al rechazar el alta; conservar ese contrato y volver a crear.
            Assert.Null(await models.GetAsync(id));
            Assert.True(await db.Positions.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync());
            var corrected = await models.SaveAsync(null, new("ALTA", "Alta corregida", "", "Medium", "Active", [], null, "Alta corregida"));
            Assert.NotEqual(id, corrected.Id); id = corrected.Id;
        }
        else
        {
            var pending = (await labor.GetAsync(id))!; Assert.Equal("Pending", pending.Status);
            await labor.SaveAsync(id, PutLaborRoleModelRequest.From(pending).ToSaveRequest() with { Name = "Alta corregida", Status = "Active", Reason = "Alta corregida" });
        }
        var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
        Assert.NotEqual(first.Id, task.Id); Assert.Equal(ExecutionOperationTypes.Create, task.OperationType);
        Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.Status == "Pending").ToArrayAsync());
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.Equal("{}", snapshot.BeforeJson); Assert.NotNull(snapshot.ApplicationCheckpointJson);
        await RunAsync(db, task);
        async Task Apply()
        {
            if (position) await models.ApplyProposedModelByInternalTaskIdAsync(task.Id);
            else await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                .ApplyLaborRoleModelChangeByInternalIdAsync(task.EntityId!.Value, snapshot.AfterJson, task.Id);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(Apply); db.ChangeTracker.Clear();
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Alta corregida aprobada"))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); await RunAsync(db, task); await Apply();
        Assert.Equal("Active", position ? (await models.GetAsync(id))!.Status : (await labor.GetAsync(id))!.Status);
        Assert.Equal("Alta corregida", position ? (await models.GetAsync(id))!.Name : (await labor.GetAsync(id))!.Name);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        await Apply();
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, "worker-posicion", new(true));
        var applied = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", applied.Kind); Assert.Equal(task.PublicId, applied.SourceId); Assert.Equal(id, applied.ResourceId);
        Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == applied.Id).ToArrayAsync()).RecipientSysUserId);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task FailedFormalCreationMustBeResolvedBeforeRegisteringAnotherProposal(bool position)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var models = Models(db); var labor = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db), null!);
        var id = position ? (await models.SaveAsync(null, new("ALTA", "Pendiente", "", "Medium", "Active", [], null, null))).Id
            : (await labor.SaveAsync(null, new("ALTA", "Pendiente", "", "Medium", "Active", [], [], null, null))).Id;
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        if (position)
        {
            var pending = (await models.GetAsync(id))!; Assert.Equal(task.PublicId, pending.ReconciliationTaskId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => models.SaveAsync(id,
                PutPositionLaborRoleModelRequest.From(pending).ToSaveRequest() with { Name = "No reemplazar", Status = "Active" }));
        }
        else
        {
            var pending = (await labor.GetAsync(id))!; Assert.Equal(task.PublicId, pending.ModelChangeTaskId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => labor.SaveAsync(id,
                PutLaborRoleModelRequest.From(pending).ToSaveRequest() with { Name = "No reemplazar", Status = "Active" }));
        }
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
