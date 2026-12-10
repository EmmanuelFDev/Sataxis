using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class JointModelApprovalSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SingleOperationCannotApplyBeforeItsDurableApproval()
        => VerifySingleOperationApplicationAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SingleOperationCannotApplyAfterItsApprovalWasRejected()
        => VerifySingleOperationApplicationAsync(true);

    private static async Task VerifySingleOperationApplicationAsync(bool reject)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "Nombre propuesto", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var requirement = Assert.Single(ModelChangeApprovalRequirements.Read(task.PayloadJson));
        Assert.Equal("Position/UpdateAttributes", requirement.FlowKey);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal("Pending", flow.Status);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Equal(original.RowVersion, Convert.ToBase64String((await db.Positions.SingleAsync()).RowVersion));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);

        task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused;
        await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        var decision = reject
            ? await decisions.RejectAsync(task.PublicId, new("Cambio rechazado", flow.PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Cambio aprobado", flow.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        using (var result = System.Text.Json.JsonDocument.Parse(task.ResultJson))
            Assert.Equal(!reject, result.RootElement.GetProperty("approved").GetBoolean());
        if (!reject)
        {
            var ready = await decisions.ApplyNowAsync(new AccessChangeTaskSelectionRequest([task.PublicId]));
            Assert.Equal(UseCaseHttpStatus.Ok, ready.Status);
            Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        }
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        if (reject)
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        else
            await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);

        await using var verify = fixture.CreateContext();
        var saved = await verify.Positions.SingleAsync();
        Assert.Equal(reject ? "Original" : "Nombre propuesto", saved.Name);
        Assert.Equal("Active", saved.Status);
        Assert.Equal(!reject, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        Assert.Equal(reject ? "Rejected" : "Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
    }
}
