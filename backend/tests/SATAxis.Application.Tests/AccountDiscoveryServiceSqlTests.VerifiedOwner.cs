using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task VerifiedExactExternalIdentityResolvesPolicyCollisionButSameNameWithAnotherIdentityDoesNot()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        long accountId;
        long linkId;
        Guid connectorPublicId;

        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            var identification = ConnectorAccountIdentification.From(connector, seed.Application);
            connectorPublicId = connector.PublicId;
            var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(account);
            await db.SaveChangesAsync();
            var link = new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ExternalScope = identification.ExternalAccountScope,
                ExternalAccountIdType = identification.ExternalAccountIdType,
                ExternalAccountId = "otro-objeto", ObservedAccountName = account.Username,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
            };
            db.Add(link);
            await db.SaveChangesAsync();
            accountId = account.Id;
            linkId = link.Id;

            var preview = await Service(db).PreviewExternalAsync(connectorPublicId, seed.PersonPublicId);
            Assert.Equal("Ambiguous", Assert.Single(preview.Matches).Status);
            var first = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Empty(first.AccountIds);
            Assert.Equal("Ambiguous", (await db.AccountDiscoveryObservations.SingleAsync()).Status);
        }

        long nextRunId;
        await using (var db = fixture.CreateContext())
        {
            var link = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == linkId);
            link.ExternalAccountId = "1";
            link.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
            await db.SaveChangesAsync();
            var unresolvedPreview = await Service(db).PreviewExternalAsync(connectorPublicId, seed.PersonPublicId);
            Assert.Equal("Ambiguous", Assert.Single(unresolvedPreview.Matches).Status);
            link.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
            var campaignId = await db.CertificationCampaignRuns.Where(x => x.Id == seed.Run)
                .Select(x => x.CertificationCampaignId).SingleAsync();
            var nextRun = new CertificationCampaignRun
            {
                CertificationCampaignId = campaignId, RunNumber = "DISCOVERY-VERIFIED-" + Guid.NewGuid().ToString("N")
            };
            db.Add(nextRun);
            await db.SaveChangesAsync();
            nextRunId = nextRun.Id;

            var preview = await Service(db).PreviewExternalAsync(connectorPublicId, seed.PersonPublicId);
            var match = Assert.Single(preview.Matches);
            Assert.Equal("Unique", match.Status);
            Assert.Equal(seed.PersonPublicId, match.PersonId);
            Assert.Equal(2, match.CandidatePersonIds.Count);

            var result = await Service(db).PrepareAsync(nextRunId, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal(accountId, Assert.Single(result.AccountIds));
        }

        await using var verify = fixture.CreateContext();
        var observation = await verify.AccountDiscoveryObservations.SingleAsync(x => x.AccountDiscoveryExecution!.CertificationCampaignRunId == nextRunId);
        Assert.Equal("Applied", observation.Status);
        Assert.Equal(seed.Person, observation.PersonId);
        Assert.Equal(accountId, observation.AccountId);
        Assert.Null(observation.AccountOwnershipResolutionId);
        Assert.Contains("vínculo verificado", observation.Message);
        Assert.Empty(await verify.AccountOwnershipResolutions.ToArrayAsync());
    }
}
