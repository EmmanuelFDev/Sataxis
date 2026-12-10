using SATAxis.Application.AccountDiscovery;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountDiscoveryInputRevalidationTests
{
    [Fact]
    public async Task ABlockedInputStillDetectsARealChangeAndReturnWhileItsErrorCodeRemainsTheSame()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("blocked-main-input-" + Guid.NewGuid().ToString("N")).Options);
        var person = new Person { EmployeeNumber = "001", FirstName = "Ana", LastName = "Pérez" };
        var platform = new TechnicalPlatform { Code = "AD", Name = "Directorio" };
        db.AddRange(person, platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "AD", Name = "AD", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "AD", Name = "AD", TechnicalConnectionId = connection.Id };
        var account = new Account { Username = "principal", IsMainAccount = true, PersonId = person.Id,
            TechnicalPlatformId = platform.Id };
        db.AddRange(connector, account); await db.SaveChangesAsync();
        db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connection.Id, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict });
        await db.SaveChangesAsync();
        var reader = new AccountDiscoveryInputReader(db);
        var policy = new AccountNamePolicy("{{MainAccountName}}");
        var frozen = await reader.ReadAsync(policy, default);
        Assert.Equal("MainAccountIdentityConflict", Assert.Single(frozen).ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(frozen[0].Revision));
        account.Username = "renombrada"; await db.SaveChangesAsync();
        var changed = await reader.ReadAsync(policy, default);
        Assert.Equal(frozen[0].ErrorCode, Assert.Single(changed).ErrorCode);
        Assert.Single(AccountDiscoveryInputReader.ChangedInputs(frozen, changed));
        account.Username = "principal"; await db.SaveChangesAsync();
        Assert.Single(AccountDiscoveryInputReader.ChangedInputs(frozen, await reader.ReadAsync(policy, default)));
    }

    [Fact]
    public void VerifiedRefreshDoesNotRewriteOrPromoteAnInitiallyBlockedInput()
    {
        var person = Guid.NewGuid(); var account = Guid.NewGuid(); var epoch = Guid.NewGuid();
        var frozen = new AccountDiscoveryPersonInput(person, null, "same-frozen-input",
            new(person, account, "principal", epoch, "MainAccountIdentityConflict", "Origen pendiente de revalidación", []),
            "MainAccountIdentityConflict", "Origen pendiente de revalidación");
        var current = frozen with { Pattern = AccountNamePolicyTemplate.Parse(new("{{MainAccountName}}", false))
            .Bind(new Dictionary<string, string?> { ["MainAccountName"] = "principal" }),
            MainAccount = frozen.MainAccount! with { Status = "Available", Error = null }, ErrorCode = null, Error = null };
        Assert.Empty(AccountDiscoveryInputReader.ChangedInputs([frozen], [current]));
        Assert.Null(frozen.Pattern);
        Assert.Equal("MainAccountIdentityConflict", frozen.ErrorCode);
    }

    [Theory]
    [InlineData("epoch")]
    [InlineData("account")]
    [InlineData("username")]
    [InlineData("pending")]
    [InlineData("input")]
    public void ARealChangeCannotUseTheVerifiedRefreshException(string change)
    {
        var person = Guid.NewGuid();
        var main = new MainAccountSource(person, Guid.NewGuid(), "principal", Guid.NewGuid(),
            "MainAccountIdentityConflict", "Conflicto", []);
        var frozen = new AccountDiscoveryPersonInput(person, null, "frozen", main, "MainAccountIdentityConflict", "Conflicto");
        var current = frozen with { Pattern = AccountNamePolicyTemplate.Parse(new("{{MainAccountName}}", false))
            .Bind(new Dictionary<string, string?> { ["MainAccountName"] = "principal" }),
            MainAccount = main with { Status = "Available", Error = null }, ErrorCode = null, Error = null };
        current = change switch
        {
            "epoch" => current with { MainAccount = current.MainAccount! with { IdentityRevision = Guid.NewGuid() } },
            "account" => current with { MainAccount = current.MainAccount! with { AccountId = Guid.NewGuid() } },
            "username" => current with { MainAccount = current.MainAccount! with { Username = "otra" } },
            "pending" => current with { MainAccount = current.MainAccount! with { PendingTaskIds = [Guid.NewGuid()] } },
            _ => current with { Revision = "changed" }
        };
        Assert.Single(AccountDiscoveryInputReader.ChangedInputs([frozen], [current]));
    }
}
