using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LogicalAccountDeactivationNotifiesAndWaitsForItsOwnApproval(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: true);
        data.Account.Status = "Active";
        db.Add(new ActionGovernancePolicy { Code = "DESACTIVAR", Name = "Desactivar Cuenta lógica", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.Deactivate, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = data.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var model = Model(db, data.Requester);
        var response = await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, new SaveAccountModelRequest
        {
            RowVersion = data.Account.RowVersion, Username = data.Account.Username, Domain = data.Account.Domain,
            IsPrivileged = data.Account.IsPrivileged, Notes = data.Account.Notes, Status = "Inactive", OperationReason = "Desactivar Cuenta lógica de prueba"
        });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.Deactivate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, data.Approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("Conservar activa"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await model.ApplyModelByInternalIdAsync(task.Id);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        var account = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal(approve ? "Inactive" : "Active", account.Status);
        Assert.Equal("Original", account.Notes); Assert.False(account.IsMainAccount);
        Assert.True((await verify.Accounts.SingleAsync(x => x.Id == data.Previous.Id)).IsMainAccount);
        Assert.Single(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        if (approve) await model.ApplyModelByInternalIdAsync(task.Id);
    }
}
