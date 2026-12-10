using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CertificationRetryRecoversAnInitiallyUnresolvedPrincipalAfterSourceFailure(bool interruptionAfterIdentification)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture,
            (seed.Person, seed.PersonPublicId, seed.Connector, seed.Application, seed.Run));
        Guid failedRunId;
        string originalInputs;
        int originalNotEvaluable;
        await using (var db = fixture.CreateContext())
        {
            // La fuente falla antes de identificar la principal, igual que una
            // lectura sin red. El origen y la configuración se mantienen iguales.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.DiscoveryUsers;");
            await CertificationService(db).ExecuteAsync(campaignId, "Manual");
            var failed = await db.CertificationCampaignRuns.SingleAsync(run => run.Id != seed.Run);
            failedRunId = failed.PublicId;
            originalNotEvaluable = failed.NotEvaluableCount;
            Assert.True(originalNotEvaluable > 0);
            Assert.Equal(1, failed.UnavailableEvidenceSourceCount);
            var discovery = await db.AccountDiscoveryExecutions.SingleAsync(row => row.CertificationCampaignRunId == failed.Id);
            Assert.False(discovery.EnumerationComplete);
            originalInputs = discovery.PersonInputsJson;
            var link = await db.AccountTechnicalConnections.SingleAsync(row => row.AccountId == seed.SelectedAccount);
            Assert.Null(link.ExternalAccountId);
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256)); INSERT dbo.DiscoveryUsers VALUES (1,N'nova\\jperez'),(2,N'otra'),(3,N'servicio');");
        }

        if (interruptionAfterIdentification)
        {
            await using var interrupted = fixture.CreateContext();
            var failed = await interrupted.CertificationCampaignRuns.SingleAsync(run => run.PublicId == failedRunId);
            var frozenMains = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(originalInputs)!
                .Where(input => input.MainAccount?.AccountId is not null)
                .ToDictionary(input => input.MainAccount!.AccountId!.Value, input => input.MainAccount!);
            var resolutions = await new MainAccountIdentityRevalidationService(interrupted,
                new AccountDiscoverySourceReader(interrupted, new TestProtector()), PartialUpdateSqlFixture.Audit(interrupted))
                .ResolveRetryInitialIdentitiesAsync(frozenMains, failed.Id,
                    new Dictionary<Guid, InitialMainAccountResolution>(), default);
            Assert.Equal(2, resolutions.Count);
            // Se pierde el estado en memoria, conservando sólo el comprobante
            // auditado en la misma transacción que confirmó la identidad inicial.
        }

        await using (var db = fixture.CreateContext())
            await CertificationService(db).RetryFailedSourcesAsync(failedRunId, "Manual");

        await using var verify = fixture.CreateContext();
        var original = await verify.CertificationCampaignRuns.SingleAsync(run => run.PublicId == failedRunId);
        var retry = await verify.CertificationCampaignRuns.SingleAsync(run => run.RetryOfCertificationCampaignRunId == original.Id);
        Assert.Equal(originalNotEvaluable, original.NotEvaluableCount);
        Assert.Equal(originalInputs, (await verify.AccountDiscoveryExecutions.SingleAsync(row => row.CertificationCampaignRunId == original.Id)).PersonInputsJson);
        Assert.Equal(0, retry.UnavailableEvidenceSourceCount);
        Assert.Equal(0, retry.NotEvaluableCount);
        Assert.Equal("Complete", (await verify.AccountDiscoveryExecutions.SingleAsync(row => row.CertificationCampaignRunId == retry.Id)).Status);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(2, await verify.AuditLogs.CountAsync(log => log.Action == "ResolveInitialMainAccountIdentity"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Nombre")]
    [InlineData("Titular")]
    [InlineData("Principal")]
    [InlineData("Política")]
    public async Task InitialPrincipalRetryRejectsChangedFrozenDependencies(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture,
            (seed.Person, seed.PersonPublicId, seed.Connector, seed.Application, seed.Run));
        Guid failedRunId;
        string frozen;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.DiscoveryUsers;");
            await CertificationService(db).ExecuteAsync(campaignId, "Manual");
            var failed = await db.CertificationCampaignRuns.SingleAsync(run => run.Id != seed.Run);
            failedRunId = failed.PublicId;
            frozen = (await db.AccountDiscoveryExecutions.SingleAsync(row => row.CertificationCampaignRunId == failed.Id)).PersonInputsJson;
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256)); INSERT dbo.DiscoveryUsers VALUES (1,N'nova\\jperez'),(2,N'otra'),(3,N'servicio');");
            var account = await db.Accounts.SingleAsync(row => row.Id == seed.SelectedAccount);
            if (change == "Nombre") account.Username = "otro-nombre";
            if (change == "Titular") account.PersonId = null;
            if (change == "Principal") account.IsMainAccount = false;
            if (change == "Política")
            {
                var connector = await db.Connectors.SingleAsync(row => row.Id == seed.Connector);
                var configuration = JsonNode.Parse(connector.OperationalConfigurationJson)!;
                configuration["accountNamePolicyExpression"] = "{{FirstName}}";
                connector.OperationalConfigurationJson = configuration.ToJsonString();
            }
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<AccountNamePolicyException>(() =>
                CertificationService(db).RetryFailedSourcesAsync(failedRunId, "Manual"));
        await using var verify = fixture.CreateContext();
        var original = await verify.CertificationCampaignRuns.SingleAsync(run => run.PublicId == failedRunId);
        Assert.Equal(frozen, (await verify.AccountDiscoveryExecutions.SingleAsync(row => row.CertificationCampaignRunId == original.Id)).PersonInputsJson);
        Assert.Null((await verify.AccountTechnicalConnections.SingleAsync(row => row.AccountId == seed.SelectedAccount)).ExternalAccountId);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }
}
