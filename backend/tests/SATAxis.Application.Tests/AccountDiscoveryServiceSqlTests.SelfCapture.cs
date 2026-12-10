using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdCaptureKeepsFrozenPrincipalConflictWithoutSelfInvalidationAndANewRunDetectsARealRename()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long mainId; long adConnectorId; long sqlAccountId;
        var objectGuid = Guid.NewGuid().ToString();
        string frozen; long freshRunId;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'jperez' WHERE Id=1;");
            var sqlConnector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sqlConnector.OperationalConfigurationJson)!;
            config["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("{{MainAccountName}}");
            sqlConnector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
            var directory = new TechnicalPlatform { Code = "AD-PRINCIPAL", Name = "Directorio de prueba" };
            db.Add(directory); await db.SaveChangesAsync();
            var adConnection = new TechnicalConnection { Code = "AD-PRINCIPAL", Name = "Directorio",
                TechnicalPlatformId = directory.Id, Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
                ConfigurationJson = "{\"server\":\"alias-original.invalid\"}" };
            db.Add(adConnection); await db.SaveChangesAsync();
            var adConnector = new Connector { Code = "AD-PRINCIPAL", Name = "Identidad principal",
                TechnicalConnectionId = adConnection.Id };
            var main = new Account { PersonId = seed.Person, Username = "jperez", IsMainAccount = true,
                TechnicalPlatformId = directory.Id };
            var sqlAccount = new Account { PersonId = seed.Person, Username = "jperez",
                TechnicalPlatformId = sqlConnector.TechnicalConnection.TechnicalPlatformId };
            db.AddRange(adConnector, main, sqlAccount); await db.SaveChangesAsync();
            mainId = main.Id; adConnectorId = adConnector.Id; sqlAccountId = sqlAccount.Id;
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.Application, ConnectorId = adConnector.Id });
            db.AddRange(new AccountTechnicalConnection { AccountId = main.Id, ConnectorId = adConnector.Id,
                TechnicalConnectionId = adConnection.Id, ExternalAccountId = "S-1-5-21-100", ExternalAccountIdType = "SID",
                ExternalScope = ConnectorAccountIdentification.From(adConnector, seed.Application).ExternalAccountScope,
                ObservedAccountName = "jperez", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ResolutionEvidenceJson = JsonSerializer.Serialize(new { objectGuid }) },
                new AccountTechnicalConnection { AccountId = sqlAccount.Id, ConnectorId = sqlConnector.Id,
                    TechnicalConnectionId = sqlConnector.TechnicalConnectionId });
            await db.SaveChangesAsync();
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
            Assert.Equal("1", (await identity.ResolveSqlAccountForCaptureAsync(sqlAccount, sqlConnector, seed.Application, default)).ExternalAccountId);
            // El cambio de origen es anterior a la congelación; su captura debe acreditar continuidad.
            adConnection.ConfigurationJson = "{\"server\":\"alias-actual.invalid\"}";
            await db.SaveChangesAsync();
            var prepared = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("MainAccountIdentityConflict", Assert.Single(prepared.Coverage).Status);
            frozen = (await db.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson;
        }
        await using (var capture = fixture.CreateContext())
        {
            var main = await capture.Accounts.SingleAsync(x => x.Id == mainId);
            var connector = await capture.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == adConnectorId);
            var before = main.IdentityRevision;
            var identity = new AccessImpactService(capture, PartialUpdateSqlFixture.Audit(capture), null!, new TestProtector());
            Assert.True(await identity.VerifyCapturedActiveDirectoryAccountAsync(main, connector, 10,
                "S-1-5-21-100", objectGuid, "jperez", "Active", "CN=jperez", false, default));
            Assert.Equal(before, main.IdentityRevision);
        }
        await using (var validate = fixture.CreateContext())
        {
            var old = await SataxisEfTransaction.ExecuteAsync(validate, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(validate, token);
                return await Service(validate).RevalidateAsync(seed.Run, true, token);
            }, isolationLevel: IsolationLevel.Serializable);
            Assert.Equal("MainAccountIdentityConflict", Assert.Single(old.Coverage).Status);
            Assert.Equal(frozen, (await validate.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
            var next = new CertificationCampaignRun { CertificationCampaignId = (await validate.CertificationCampaigns.SingleAsync()).Id,
                RunNumber = "CAPTURA-PROPIA-" + Guid.NewGuid().ToString("N") };
            validate.Add(next); await validate.SaveChangesAsync(); freshRunId = next.Id;
            Assert.Equal("Complete", Assert.Single((await Service(validate).PrepareAsync(freshRunId, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] })).Coverage).Status);
            Assert.Empty((await Service(validate).RevalidateAsync(freshRunId, false)).InvalidAccountIds);
        }
        await using (var capture = fixture.CreateContext())
        {
            var main = await capture.Accounts.SingleAsync(x => x.Id == mainId);
            var connector = await capture.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == adConnectorId);
            var identity = new AccessImpactService(capture, PartialUpdateSqlFixture.Audit(capture), null!, new TestProtector());
            Assert.True(await identity.VerifyCapturedActiveDirectoryAccountAsync(main, connector, 11,
                "S-1-5-21-100", objectGuid, "renombrada", "Active", "CN=renombrada", false, default));
        }
        await using var verify = fixture.CreateContext();
        var changed = await SataxisEfTransaction.ExecuteAsync(verify, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(verify, token);
            return await Service(verify).RevalidateAsync(freshRunId, false, token);
        }, isolationLevel: IsolationLevel.Serializable);
        Assert.Equal("DependencyChanged", Assert.Single(changed.Coverage).Status);
        Assert.Contains(sqlAccountId, changed.InvalidAccountIds);
        Assert.Equal(frozen, (await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == seed.Run)).PersonInputsJson);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }
}
