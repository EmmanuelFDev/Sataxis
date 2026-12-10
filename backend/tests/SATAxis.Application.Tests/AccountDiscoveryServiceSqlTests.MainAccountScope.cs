using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OutsideMissingPrincipalAllowsCompleteDiscoveryButANewPrincipalInvalidatesFrozenCoverage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long outsideId;
        Guid outsidePublicId;
        long mainId;
        Guid connectorPublicId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            connectorPublicId = connector.PublicId;
            var username = await db.Database.SqlQueryRaw<string>(
                "SELECT [Username] AS [Value] FROM [dbo].[DiscoveryUsers] WHERE [Id] = 1").SingleAsync();
            var outside = new Person { EmployeeNumber = "FUERA-SIN-PRINCIPAL", FirstName = "Ana", LastName = "Gómez" };
            var main = new Account { PersonId = seed.Person, Username = username, IsMainAccount = true,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.AddRange(outside, main);
            await db.SaveChangesAsync();
            outsideId = outside.Id; outsidePublicId = outside.PublicId; mainId = main.Id;
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            configuration["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("{{MainAccountName}}");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            var identification = ConnectorAccountIdentification.From(connector, seed.Application);
            db.Add(new AccountTechnicalConnection { AccountId = main.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = "1",
                ExternalAccountIdType = identification.ExternalAccountIdType, ExternalScope = identification.ExternalAccountScope,
                ObservedAccountName = username, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
            await db.SaveChangesAsync();

            var preview = await Service(db).PreviewExternalAsync(connectorPublicId, seed.PersonPublicId);
            Assert.True(preview.EnumerationComplete);
            Assert.Null(preview.Error);
            Assert.Equal("Unique", Assert.Single(preview.Matches).Status);
            Assert.Empty(await db.AccountDiscoveryExecutions.ToArrayAsync());
            var discovery = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Complete", Assert.Single(discovery.Coverage).Status);
            Assert.Contains(mainId, discovery.AccountIds);
        }
        await using (var verify = fixture.CreateContext())
        {
            var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
            Assert.Equal("Complete", execution.Status);
            Assert.True(execution.EnumerationComplete);
            var inputs = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson)!;
            Assert.Equal("MissingMainAccount", Assert.Single(inputs.Where(input => input.PersonId == outsidePublicId)).ErrorCode);
            var observation = await verify.AccountDiscoveryObservations.SingleAsync();
            Assert.Equal(mainId, observation.AccountId);
            Assert.Equal(seed.Person, observation.PersonId);
            var initialValidation = await SataxisEfTransaction.ExecuteAsync(verify, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(verify, token);
                return await Service(verify).RevalidateAsync(seed.Run, false, token);
            }, isolationLevel: System.Data.IsolationLevel.Serializable);
            Assert.Equal("Complete", Assert.Single(initialValidation.Coverage).Status);
            Assert.Empty(initialValidation.InvalidAccountIds);
            var platformId = await verify.Accounts.Where(account => account.Id == mainId).Select(account => account.TechnicalPlatformId).SingleAsync();
            verify.Add(new Account { PersonId = outsideId, Username = "otra", IsMainAccount = true, TechnicalPlatformId = platformId });
            await verify.SaveChangesAsync();
        }
        await using var revalidation = fixture.CreateContext();
        var result = await SataxisEfTransaction.ExecuteAsync(revalidation, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(revalidation, token);
            return await Service(revalidation).RevalidateAsync(seed.Run, false, token);
        }, isolationLevel: System.Data.IsolationLevel.Serializable);
        Assert.Equal("DependencyChanged", Assert.Single(result.Coverage).Status);
        Assert.Contains(mainId, result.InvalidAccountIds);
        var frozen = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(
            (await revalidation.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson)!;
        Assert.Equal("MissingMainAccount", Assert.Single(frozen.Where(input => input.PersonId == outsidePublicId)).ErrorCode);
    }
}
