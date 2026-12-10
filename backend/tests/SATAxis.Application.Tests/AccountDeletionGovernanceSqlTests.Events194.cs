using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDeletionGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountDeletionEvent194KeepsOneFinalOnlyForItsRequesterAndPreservesHistory(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (account, other, requester, _) = await SeedAsync(setup, false);
        (await setup.ActionGovernancePolicies.SingleAsync()).ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        setup.Add(new SysUser { Username = "titular-194", PersonId = account.PersonId, IsActive = true }); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var personId = await db.Persons.Where(x => x.Id == account.PersonId).Select(x => x.PublicId).SingleAsync();
        var response = await Service(db, requester).DeleteAccountAsync(personId, account.PublicId, new("Baja privada de prueba"));
        Assert.True((int)response.Status < 400);
        if (governed)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            Assert.True((int)(await Service(db, requester).ApplyDeleteAccountByInternalIdAsync(account.Id, root.Id)).Status < 400);
            Assert.True((int)(await Service(db, requester).ApplyDeleteAccountByInternalIdAsync(account.Id, root.Id)).Status < 400);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(account.PublicId, fact.ResourceId); Assert.Contains("eliminada", fact.Title);
        Assert.DoesNotContain("privada", fact.Summary);
        Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
        Assert.True(await db.Accounts.IgnoreQueryFilters().AnyAsync(x => x.Id == account.Id && x.IsDeleted));
        Assert.True(await db.Accounts.AnyAsync(x => x.Id == other.Id));
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }
}
