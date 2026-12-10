using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapInitialMainAccountKeepsNaturalIdentityBeforeFreezingDiscovery()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person);
        await using (var db = fixture.CreateContext())
        {
            var account = await db.Accounts.SingleAsync(); account.IsMainAccount = true;
            var connector = await db.Connectors.SingleAsync();
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountNamePolicyMode = "Custom",
                accountNamePolicyExpression = "{{MainAccountName}}", accountNamePolicyCaseSensitive = false,
                accountNamePolicyRevision = Guid.NewGuid() });
            await db.SaveChangesAsync();
            var result = await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Single(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("NaturalKeyVerified", (await verify.AccountTechnicalConnections.SingleAsync()).ResolutionStatus);
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "ResolveInitialMainAccountIdentity").ToArrayAsync());
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        Assert.Equal("Complete", execution.Status);
        var input = Assert.Single(JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson)!);
        Assert.Equal((await verify.Accounts.SingleAsync()).IdentityRevision, input.MainAccount!.IdentityRevision);
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapDiscoveryPersistsNaturalIdentityWithoutCreatingAccountsRecipientsOrAccesses()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person);
        await using (var db = fixture.CreateContext())
        {
            var result = await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Single(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.Accounts.ToArrayAsync());
        var link = await verify.AccountTechnicalConnections.SingleAsync();
        Assert.Equal("001:JPEREZ", link.ExternalAccountId);
        Assert.Equal("SapClientUserName", link.ExternalAccountIdType);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified, link.ResolutionStatus);
        Assert.Contains("\"accountRecreationDetected\":false", link.ResolutionEvidenceJson);
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        Assert.True(execution.EnumerationComplete); Assert.Equal("Complete", execution.Status);
        // El inventario lee tres nombres; sólo la coincidencia de esta población se persiste como descubrimiento.
        Assert.Single(await verify.AccountDiscoveryObservations.ToArrayAsync());
        Assert.Equal("Applied", (await verify.AccountDiscoveryObservations.SingleAsync(x => x.AccountName == "JPEREZ")).Status);
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalRoleAssignments.ToArrayAsync());
        var validation = await SapDiscoveryService(verify).RevalidateAsync(seed.Run, true);
        Assert.Empty(validation.InvalidAccountIds);
        Assert.Equal("Complete", Assert.Single(validation.Coverage).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapDiscoveryRevalidationStillRejectsChangedIdentityAndUnverifiedStatus()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person);
        await using var db = fixture.CreateContext();
        await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var link = await db.AccountTechnicalConnections.SingleAsync();
        var originalId = link.ExternalAccountId; var originalScope = link.ExternalScope;
        var originalName = link.ObservedAccountName; var originalType = link.ExternalAccountIdType;
        foreach (var change in new[] { "nombre", "identificador", "ambito", "tipo", "estado" })
        {
            link.ObservedAccountName = change == "nombre" ? "OTRO" : originalName;
            link.ExternalAccountId = change == "identificador" ? "001:OTRO" : originalId;
            link.ExternalScope = change == "ambito" ? "otro-destino" : originalScope;
            link.ExternalAccountIdType = change == "tipo" ? "SID" : originalType;
            link.ResolutionStatus = change == "estado"
                ? AccountTechnicalConnectionResolutionStatuses.PendingResolution
                : AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified;
            await db.SaveChangesAsync();
            var validation = await SapDiscoveryService(db).RevalidateAsync(seed.Run, false);
            Assert.Contains(link.AccountId, validation.InvalidAccountIds);
            Assert.Equal("ExternalIdentityChanged", Assert.Single(validation.Coverage).Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapIncompleteDiscoveryDoesNotAttributeOrReplaceTheExistingAccountIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person, "inventorypartial");
        await using (var db = fixture.CreateContext())
            await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        await using var verify = fixture.CreateContext();
        Assert.False((await verify.AccountDiscoveryExecutions.SingleAsync()).EnumerationComplete);
        Assert.Empty(await verify.AccountDiscoveryObservations.ToArrayAsync());
        var link = await verify.AccountTechnicalConnections.SingleAsync();
        Assert.True(string.IsNullOrEmpty(link.ExternalAccountId));
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, link.ResolutionStatus);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapDiscoveryRejectsAnAccountThatCannotBeConfirmedAfterEnumeration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person, "inventoryverifyfailure");
        await using (var db = fixture.CreateContext())
            await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        await using var verify = fixture.CreateContext();
        Assert.Equal("ExternalIdentityChanged", (await verify.AccountDiscoveryObservations.SingleAsync(x => x.AccountName == "JPEREZ")).Status);
        Assert.True(string.IsNullOrEmpty((await verify.AccountTechnicalConnections.SingleAsync()).ExternalAccountId));
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }

    private static AccountDiscoveryService SapDiscoveryService(SataxisDbContext db)
    {
        var main = new MainAccountService(db, new AccessChangeTaskApplicationService(db,
            PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)), PartialUpdateSqlFixture.Audit(db));
        return new(db, new AccountPolicyService(db, main), new(db),
            new(db, new TestProtector(), sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath())),
            new(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location), PartialUpdateSqlFixture.Audit(db));
    }

    private static async Task ConfigureSapDiscoveryAsync(PartialUpdateSqlFixture fixture, long connectorId,
        long personId, string mode = "inspect")
    {
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == connectorId);
        connector.TechnicalConnection.Type = TechnicalConnectionTypes.SapRoles;
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(SapRoleClientTests.Configuration(mode));
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountNamePolicyMode = "Custom",
            accountNamePolicyExpression = "{{Left(FirstName,1)}}{{LastName}}", accountNamePolicyCaseSensitive = false,
            accountNamePolicyRevision = Guid.NewGuid() });
        var account = new Account { PersonId = personId, Username = "JPEREZ",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.Add(account); await db.SaveChangesAsync();
        db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId });
        await db.SaveChangesAsync();
    }
}
