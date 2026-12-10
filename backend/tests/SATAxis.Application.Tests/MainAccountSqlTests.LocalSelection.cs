using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class MainAccountSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SavingAccountNotesDoesNotModifyItsPrincipalSelectionOrQueueWork()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var service = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), audit, modelTasks: tasks);
        var account = await db.Accounts.SingleAsync(row => row.PublicId == ids.First);
        var result = await service.SaveModelAsync(ids.Person, account.PublicId, new SaveAccountModelRequest
        {
            RowVersion = account.RowVersion, Username = account.Username, Domain = account.Domain, IsPrivileged = account.IsPrivileged,
            Status = account.Status, Notes = "Nota de cuenta", OperationReason = "Documentar la cuenta"
        });
        var receipt = Assert.IsType<AccountModelSaveResponse>(result.Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, receipt.Task?.ApplicationStatus);
        var saved = await db.Accounts.AsNoTracking().SingleAsync(row => row.PublicId == ids.First);
        Assert.True(saved.IsMainAccount);
        Assert.Equal("Nota de cuenta", saved.Notes);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SelectingMainAccountAfterApprovalDoesNotCreateAWorkerJob()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedApprovalAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(requester).ForSubmission(), audit: audit);
        var service = new MainAccountService(db, tasks, audit);
        var source = await service.ReadAsync(ids.Person);
        var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.Second);
        var result = await service.ChangeAsync(ids.Person, new ChangeMainAccountRequest
        {
            AccountId = ids.Second, IsMainAccount = true, RowVersion = account.RowVersion,
            CurrentMainAccountId = source.AccountId, CurrentMainAccountRevision = source.IdentityRevision,
            OperationReason = "Cambiar la Cuenta principal"
        });
        var task = Assert.IsType<AccessChangeTaskDto>(result.Value);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, task.ApplicationStatus);
        var pending = await service.ReadAsync(ids.Person);
        Assert.Equal(ids.First, pending.AccountId);
        Assert.Equal(task.Id, Assert.Single(pending.PendingChanges!).TaskId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());

        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var decision = new AccessChangeTaskApplicationService(db, new ApprovalActor(approver), audit: audit);
        var applied = Assert.IsType<AccessChangeTaskDto>((await decision.ApproveAsync(task.Id, new("Aprobado", flow.PublicId))).Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, applied.ApplicationStatus);
        Assert.Equal(ids.Second, (await service.ReadAsync(ids.Person)).AccountId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }
}
