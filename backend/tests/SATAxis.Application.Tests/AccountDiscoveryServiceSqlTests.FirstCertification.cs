using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FirstCertificationResolvesPolicyCollisionWithCustomSqlIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection)
                .SingleAsync(x => x.Id == seed.Connector);
            var mechanism = Assert.Single(ConnectorAccessMechanisms.Read(connector));
            var query = "SELECT u.Username AS UserName, u.Username AS ExternalAccountId, N'SAT' AS ApplicationCode, "
                + "a.PermissionCode AS AccessCode FROM dbo.DiscoveryUsers u "
                + "JOIN dbo.DiscoveryAccess a ON a.AccountId = u.Id";
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            config["accountSource"] = JsonSerializer.SerializeToElement("Custom");
            config["accountEnumerationQuery"] = JsonSerializer.SerializeToElement("SELECT Username AS ExternalAccountId, Username AS AccountName FROM dbo.DiscoveryUsers;");
            config["lookupByExternalIdCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP (2) Username AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=@ExternalAccountId;");
            config["lookupByNameCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP (2) Username AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=@UserName;");
            config["mechanisms"] = JsonSerializer.SerializeToElement(new[] { mechanism with { AccessQuery = query,
                ScopedAccessQuery = query + " WHERE u.Username IN ({{SATAxisExternalAccountIdParameters}})" } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
            var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(account);
            await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db))
                .ExecuteAsync(campaignId, "Manual");
        }

        await using var verify = fixture.CreateContext();
        var observation = await verify.AccountDiscoveryObservations.AsNoTracking().SingleAsync();
        var link = await verify.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal("Applied", observation.Status);
        Assert.Equal(seed.Person, observation.PersonId);
        Assert.Equal(link.AccountId, observation.AccountId);
        Assert.Equal("ExternalId", link.ExternalAccountIdType);
        Assert.Equal("nova\\jperez", link.ExternalAccountId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, link.ResolutionStatus);
        Assert.Single(await verify.ConnectorRuns.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FirstCertificationResolvesPendingAccountWithoutExtraCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        long accountId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection)
                .SingleAsync(x => x.Id == seed.Connector);
            var account = new Account
            {
                PersonId = seed.Person,
                Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
            };
            db.Add(account);
            await db.SaveChangesAsync();
            accountId = account.Id;
            db.Add(new AccountTechnicalConnection
            {
                AccountId = account.Id,
                ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "TestData"
            });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db))
                .ExecuteAsync(campaignId, "Manual");
        }

        await using var verify = fixture.CreateContext();
        var discovery = await verify.AccountDiscoveryExecutions.AsNoTracking()
            .SingleAsync(x => x.ConnectorId == seed.Connector);
        var observation = await verify.AccountDiscoveryObservations.AsNoTracking().SingleAsync();
        var link = await verify.AccountTechnicalConnections.AsNoTracking()
            .SingleAsync(x => x.AccountId == accountId);
        Assert.Equal("Applied", observation.Status);
        Assert.Equal(seed.Person, observation.PersonId);
        Assert.Equal(accountId, observation.AccountId);
        Assert.Equal("Complete", discovery.Status);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, link.ResolutionStatus);
        Assert.Equal("1", link.ExternalAccountId);
        var captureRuns = await verify.ConnectorRuns.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Single(captureRuns);
        Assert.True(captureRuns[0].StartedAt >= observation.CreatedAt);
        Assert.DoesNotContain(await verify.CertificationItems.AsNoTracking().ToArrayAsync(),
            item => item.AccessKind == "AccountDiscovery" && item.PersonId == seed.Person);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DuplicatePendingAccountsDoNotResolvePolicyCollisionByName()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection)
                .SingleAsync(x => x.Id == seed.Connector);
            var otherPerson = await db.Persons.SingleAsync(x => x.Id != seed.Person);
            var accounts = new[] { seed.Person, otherPerson.Id }.Select(personId => new Account
            {
                PersonId = personId, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
            }).ToArray();
            db.AddRange(accounts);
            await db.SaveChangesAsync();
            db.AddRange(accounts.Select(account => new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution
            }));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
            await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });

        await using var verify = fixture.CreateContext();
        Assert.Equal("Ambiguous", (await verify.AccountDiscoveryObservations.AsNoTracking().SingleAsync()).Status);
        Assert.All(await verify.AccountTechnicalConnections.AsNoTracking().ToArrayAsync(),
            link => Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, link.ResolutionStatus));
    }
}
