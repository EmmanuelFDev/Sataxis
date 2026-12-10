using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteEnumerationTracksHistoricalSidEvenWhenRenamedOutsideThePattern()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var destinations = new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] };
        await Service(db).PrepareAsync(seed.Run, [seed.Person], destinations);
        var first = await db.AccountDiscoveryExecutions.SingleAsync();
        var campaignId = (await db.CertificationCampaignRuns.SingleAsync()).CertificationCampaignId;
        var original = await db.AccountDiscoveryObservations.SingleAsync();
        var item = new CertificationItem { CertificationCampaignId = campaignId, CertificationCampaignRunId = seed.Run,
            PersonId = seed.Person, AccessKind = "PlatformAccount", AccessComparisonResult = "Excess",
            ObservedAccessSourcesJson = JsonSerializer.Serialize(new[] { new CertificationObservedSource("PlatformAccount", seed.Connector,
                null, original.ExternalAccountId, "Conector", first.StartedAt, $"account-discovery-observation:{original.PublicId}") }) };
        db.Add(item); await db.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "QA-HISTORICA", PersonId = seed.Person, ConnectorId = seed.Connector,
            CertificationCampaignId = campaignId, CertificationItemId = item.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess };
        db.Add(deviation); await db.SaveChangesAsync();
        // El SID/clave 1 sigue existiendo con un nombre que ya no coincide con la política.
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'nombre.distinto' WHERE Id=1");
        async Task<long> Prepare()
        {
            var run = new CertificationCampaignRun { CertificationCampaignId = campaignId, RunNumber = Guid.NewGuid().ToString() };
            db.Add(run); await db.SaveChangesAsync();
            await Service(db).PrepareAsync(run.Id, [seed.Person], destinations);
            run.Status = CertificationCampaignRunStatuses.PendingVerification; run.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return (await db.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Id;
        }
        var renamed = await Prepare();
        Assert.False(await db.AccountDiscoveryObservations.AnyAsync(x => x.AccountDiscoveryExecutionId == renamed
            && x.Status == AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent));
        Assert.Equal(AccessDeviationStatuses.Open, deviation.Status);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryUsers WHERE Id=1");
        var absent = await Prepare();
        db.ChangeTracker.Clear();
        var proof = await db.AccountDiscoveryObservations.SingleAsync(x => x.AccountDiscoveryExecutionId == absent);
        Assert.Equal("1", proof.ExternalAccountId); Assert.Equal(AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent, proof.Status);
        Assert.Equal("[]", proof.CandidatePersonIdsJson); Assert.Null(proof.PersonId); Assert.Null(proof.AccountId);
        Assert.True((await db.AccountDiscoveryExecutions.SingleAsync(x => x.Id == absent)).EnumerationComplete);
        Assert.Equal("Uncatalogued", (await db.AccountDiscoveryObservations.SingleAsync(x => x.AccountDiscoveryExecutionId == first.Id)).Status);
        Assert.Equal(AccessDeviationStatuses.Closed, (await db.AccessDeviations.SingleAsync()).Status);
        Assert.Single(await db.AccessDeviationDetections.ToArrayAsync());
        Assert.Equal("Excess", (await db.CertificationItems.SingleAsync()).AccessComparisonResult);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
