using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapPreviousIdentityScopeProtectsTheSameEntitlementForAnotherAccount(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, role);
        await using var db = fixture.CreateContext();
        var account = await db.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        var original = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.AccountId);
        var other = new Account { Username = "CUENTA_ANTERIOR", TechnicalPlatformId = account.TechnicalPlatformId };
        db.Add(other);
        await db.SaveChangesAsync();
        var previous = new AccountTechnicalConnection
        {
            AccountId = other.Id, ConnectorId = original.ConnectorId, TechnicalConnectionId = original.TechnicalConnectionId,
            ExternalAccountId = original.ExternalAccountId, ExternalAccountIdType = original.ExternalAccountIdType,
            ExternalScope = "revision-anterior", ResolutionStatus = original.ResolutionStatus
        };
        db.Add(previous);
        var state = new TechnicalAccessAssignmentStateService(db);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "otra-cuenta", "Origen en otra Cuenta");
        if (role) await state.SynchronizeRoleJustificationsAsync(other.Id, null, seed.AccessId, [source], "Alta");
        else await state.SynchronizePermissionJustificationsAsync(other.Id, null, seed.AccessId, [source], "Alta");
        await db.SaveChangesAsync();

        Assert.Contains("Origen en otra Cuenta", await FindAsync(seed.AccountId));
        Assert.Empty(await FindAsync(other.Id));
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result);
        Assert.Contains("otro origen", result.ErrorMessage);
        Assert.Equal(0, target.Attempts);
        Assert.Empty(await db.Set<SapRoleWriteAttempt>().AsNoTracking().ToListAsync());

        await db.AccountTechnicalConnections.Where(x => x.Id == previous.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.ExternalAccountId, "002:ZSAXRFC01"));
        Assert.Empty(await FindAsync(seed.AccountId));

        Task<string[]> FindAsync(long accountId) => SharedPhysicalAccessRequirement.FindAsync(db, accountId,
            role ? seed.AccessId : null, role ? null : seed.AccessId, default);
    }
}
