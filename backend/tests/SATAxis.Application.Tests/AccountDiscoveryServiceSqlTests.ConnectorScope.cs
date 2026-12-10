using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PermissionScopeDoesNotRequireEvidenceFromAnotherApplicationConnector(bool odbc, bool differentApplication)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        Guid excludedConnectorId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection)
                .SingleAsync(x => x.Id == seed.Connector);
            if (odbc)
                await ConfigureCustomCertificationSourceAsync(db, connector, odbc: true);
            var excluded = new Connector
            {
                Code = "OUTSIDE-SCOPE", Name = "Conector ajeno al alcance",
                TechnicalConnectionId = connector.TechnicalConnectionId,
                OperationalConfigurationJson = connector.OperationalConfigurationJson
            };
            var outsideApplicationId = seed.Application;
            if (differentApplication)
            {
                var outsideApplication = new BusinessApplication { Code = "OUTSIDE-APP", Name = "Aplicación fuera del alcance" };
                db.Add(outsideApplication);
                await db.SaveChangesAsync();
                outsideApplicationId = outsideApplication.Id;
            }
            var account = new Account
            {
                PersonId = seed.Person, TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
                Username = "nova\\jperez", Status = "Active"
            };
            db.AddRange(excluded, account);
            await db.SaveChangesAsync();
            excludedConnectorId = excluded.PublicId;
            db.BusinessApplicationConnectors.Add(new()
            { BusinessApplicationId = outsideApplicationId, ConnectorId = excluded.Id });
            await db.SaveChangesAsync();
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
            Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, seed.Application, default));
            Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, excluded, outsideApplicationId, default));
            var links = await db.AccountTechnicalConnections.Where(x => x.AccountId == account.Id).ToArrayAsync();
            Assert.Equal(2, links.Select(link => link.ConnectorId).Distinct().Count());
            Assert.Single(links.Select(link => link.ExternalAccountId).Distinct());
            foreach (var link in links)
            {
                var bindingId = await db.BusinessApplicationConnectors
                    .Where(x => x.BusinessApplicationId == (link.ConnectorId == excluded.Id ? outsideApplicationId : seed.Application)
                        && x.ConnectorId == link.ConnectorId)
                    .Select(x => x.Id).SingleAsync();
                db.ApplicationConnectorAccountRecipients.Add(new()
                {
                    PersonId = seed.Person, BusinessApplicationConnectorId = bindingId,
                    AccountTechnicalConnectionId = link.Id, Status = "Active"
                });
            }
            await db.SaveChangesAsync();
            await RequireSupportPermissionAsync(db, seed.Person);
            var permission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "SUPPORT");
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
            campaign.ScopeJson = JsonSerializer.Serialize(new
            {
                scopeDefinition = new CertificationScopeDefinition("OrganizationalToTechnical",
                    new(false, [new("Person", [seed.PersonPublicId])]),
                    new(false, [new("TechnicalPermission", [permission.PublicId])]))
            });
            await db.SaveChangesAsync();
            await CertificationService(db, resolveDimensions: true).ExecuteAsync(campaignId, "Manual");
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var sources = JsonSerializer.Deserialize<CertificationEvidenceSourceResult[]>(run.EvidenceSourcesJson)!;
        Assert.Single(sources);
        Assert.DoesNotContain(sources, source => source.ConnectorId == excludedConnectorId);
        var items = await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync();
        Assert.True(items.Any(item => item.AccessCode == "SUPPORT"
            && item.AccessComparisonResult == CertificationAccessComparisonResults.Compliant),
            string.Join("\n", items.Select(item => item.EvaluationExplanation)));
        Assert.DoesNotContain(items, item => item.AccessKind == CertificationAccessKinds.EvidenceCoverage);
        Assert.Equal(CertificationEvidenceStatuses.Complete, run.EvidenceStatus);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomAccountLookupPreservesStableIdentityAcrossRenameAndRejectsAmbiguousName(bool odbc)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureCertificationAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
        await ConfigureCustomCertificationSourceAsync(db, connector, odbc);
        var configuration = JsonNode.Parse(connector.OperationalConfigurationJson)!.AsObject();
        const string lookup = "SELECT CONVERT(nvarchar(20), Id) AS ExternalAccountId, Username AS ResolvedAccountName "
            + "FROM dbo.DiscoveryUsers WHERE ";
        configuration["lookupByNameCommandTemplate"] = lookup + "Username=@UserName";
        configuration["lookupByExternalIdCommandTemplate"] = lookup + "CONVERT(nvarchar(20), Id)=@ExternalAccountId";
        connector.OperationalConfigurationJson = configuration.ToJsonString();
        var account = new Account
        {
            PersonId = seed.Person, Username = @"nova\jperez",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
        };
        var ambiguous = new Account
        {
            PersonId = seed.Person, Username = "servicio",
            TechnicalPlatformId = account.TechnicalPlatformId
        };
        db.AddRange(account, ambiguous);
        await db.SaveChangesAsync();
        var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
        Assert.Equal("1", await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, seed.Application, default));
        var original = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == account.Id);

        await db.Database.ExecuteSqlRawAsync("""
            UPDATE dbo.DiscoveryUsers SET Username=N'nova\renombrado' WHERE Id=1;
            INSERT dbo.DiscoveryUsers VALUES (4,N'novA\jperez'),(5,N'servicio');
            """);
        Assert.True(await identity.VerifyCapturedSqlAccountAsync(account, connector, seed.Application, seed.Run,
            @"nova\renombrado", default, "1"));
        Assert.Equal("1", original.ExternalAccountId);
        Assert.Equal(@"nova\renombrado", original.ObservedAccountName);

        var result = await identity.ResolveSqlAccountForCaptureAsync(ambiguous, connector, seed.Application, default);
        Assert.Null(result.ExternalAccountId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Conflict, result.ObservationStatus);
        Assert.False(await db.AccountTechnicalConnections.AnyAsync(x =>
            x.AccountId == ambiguous.Id && x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified));
    }
}
