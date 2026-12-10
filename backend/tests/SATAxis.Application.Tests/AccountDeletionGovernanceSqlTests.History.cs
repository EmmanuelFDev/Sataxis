using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDeletionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountDeletionPreservesAlreadyRetiredRecipientReferencesInTheTrackedGraph()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (account, other, requester, _) = await SeedAsync(db, approvals: false);
        var retired = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        retired.IsDeleted = true; retired.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var service = Service(db, requester); await RequestAsync(db, service, account);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id)).Status);
        db.ChangeTracker.Clear();
        Assert.True((await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).IsDeleted);
        Assert.False((await db.Accounts.SingleAsync(x => x.Id == other.Id)).IsDeleted);
        var history = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Include(x => x.AccountTechnicalConnection).SingleAsync();
        Assert.True(history.IsDeleted); Assert.Equal(retired.AccountTechnicalConnectionId, history.AccountTechnicalConnectionId);
        Assert.True(history.AccountTechnicalConnection.IsDeleted);
        Assert.Equal(account.Id, history.AccountTechnicalConnection.AccountId);
    }
}
