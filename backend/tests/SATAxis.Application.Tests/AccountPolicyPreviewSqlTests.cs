using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccountPolicyPreviewSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PreviewUsesCurrentPersonAndMainAccountAndNeverCreatesAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Guid personId;
        await using (var db = fixture.CreateContext())
        {
            var person = new Person { EmployeeNumber = "001", FirstName = "Juan", LastName = "Pérez", Email = "juan@example.invalid" };
            var platform = new TechnicalPlatform { Code = "PREVIEW", Name = "Prueba" };
            db.AddRange(person, platform); await db.SaveChangesAsync(); personId = person.PublicId;
            db.Accounts.Add(new() { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "nova\\jperez" });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var main = new MainAccountService(db, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)), PartialUpdateSqlFixture.Audit(db));
            var service = new AccountPolicyService(db, main, typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location);
            var request = new AccountPolicyPreviewRequest { PersonId = personId, Expression = "{{MainAccountName}}", AccountNames = ["nova\\jperez"] };
            Assert.Equal("MissingMainAccount", (await service.PreviewAsync(request)).ErrorCode);
            var personResult = await service.PreviewAsync(new() { PersonId = personId,
                Expression = "{{Left(FirstName,1)}}{{RemoveDiacritics(LastName)}}", AccountNames = ["jperez", "JPEREZ", "xperez"] });
            Assert.Null(personResult.ErrorCode); Assert.Equal([0, 1], personResult.MatchingAccountIndices);
            Assert.Equal("Pérez", personResult.Pattern!.Inputs["LastName"]);
            var account = await db.Accounts.SingleAsync(); account.IsMainAccount = true; account.Status = "Inactive"; await db.SaveChangesAsync();
            var result = await service.PreviewAsync(request);
            Assert.Null(result.ErrorCode); Assert.Equal([0], result.MatchingAccountIndices);
            Assert.Equal(account.PublicId, result.MainAccount!.AccountId);
            var source = await main.ReadAsync(personId);
            await main.ChangeAsync(personId, new ChangeMainAccountRequest
            {
                AccountId = account.PublicId, IsMainAccount = false, RowVersion = account.RowVersion,
                CurrentMainAccountId = source.AccountId, CurrentMainAccountRevision = source.IdentityRevision,
                OperationReason = "Retirar principal"
            });
            Assert.Equal("PendingMainAccountChange", (await service.PreviewAsync(request)).ErrorCode);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.Accounts.CountAsync());
        Assert.Empty(await verify.AccountTechnicalConnections.ToListAsync());
    }
}
