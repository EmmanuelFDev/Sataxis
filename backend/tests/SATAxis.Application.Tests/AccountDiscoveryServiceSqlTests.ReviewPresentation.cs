using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReviewShowsTheHistoricalOwnerNameEvenWhenDeletedAndAbsentFromCurrentCandidates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var policy = JsonSerializer.Serialize(new AccountPolicyView(null, "Global", "Global", null,
            new string('A', 64), [], "Política de prueba."));
        var scope = Guid.NewGuid().ToString("N") + ":" + new string('B', 24);
        var previous = new AccountDiscoveryExecution
        {
            CertificationCampaignRunId = seed.Run, ConnectorId = seed.Connector,
            PolicySnapshotJson = policy, SourceRevision = new string('C', 64), ExternalScope = scope,
            ExternalAccountIdType = "SqlTableKey", Status = "Complete", PersonInputsJson = "[]", PersonCoverageJson = "[]"
        };
        var actor = new SysUser { Username = "revisor-historico", DisplayName = "Revisor" };
        db.AddRange(previous, actor);
        await db.SaveChangesAsync();
        var historicalObservation = new AccountDiscoveryObservation
        {
            AccountDiscoveryExecutionId = previous.Id, ExternalAccountId = "1", AccountName = "nova\\jperez",
            Status = "Ambiguous", CandidatePersonIdsJson = "[]", DependencyRevision = new string('D', 64)
        };
        db.Add(historicalObservation);
        await db.SaveChangesAsync();
        db.Add(new AccountOwnershipResolution
        {
            AccountDiscoveryObservationId = historicalObservation.Id, PersonId = seed.Person,
            DecidedBySysUserId = actor.Id, Reason = "Decisión histórica de prueba.", DependencyRevision = historicalObservation.DependencyRevision
        });
        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = await db.CertificationCampaignRuns.Where(x => x.Id == seed.Run)
                .Select(x => x.CertificationCampaignId).SingleAsync(),
            RunNumber = "REVIEW-" + Guid.NewGuid().ToString("N")
        };
        db.Add(run);
        await db.SaveChangesAsync();
        var current = new AccountDiscoveryExecution
        {
            CertificationCampaignRunId = run.Id, ConnectorId = seed.Connector, PolicySnapshotJson = policy,
            SourceRevision = previous.SourceRevision, ExternalScope = scope, ExternalAccountIdType = "SqlTableKey",
            Status = "Complete", PersonInputsJson = "[]", PersonCoverageJson = "[]"
        };
        db.Add(current);
        await db.SaveChangesAsync();
        var observation = new AccountDiscoveryObservation
        {
            AccountDiscoveryExecutionId = current.Id, ExternalAccountId = "1", AccountName = "nova\\jperez",
            Status = "Uncatalogued", CandidatePersonIdsJson = "[]", DependencyRevision = new string('E', 64)
        };
        db.Add(observation);
        var person = await db.Persons.SingleAsync(x => x.Id == seed.Person);
        person.FirstName = "Juan actualizado";
        person.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = Service(db);
        var execution = Assert.Single(await service.ReadRunAsync(run.PublicId));
        Assert.Equal("Identidades", execution.ConnectorName);
        Assert.Equal(scope, execution.ExternalScope);
        Assert.Equal(previous.SourceRevision, execution.SourceRevision);
        var item = Assert.Single((await service.ReadObservationsAsync(current.PublicId, 1, 25)).Items);
        Assert.Empty(item.Candidates);
        var decision = Assert.Single(item.Resolutions);
        Assert.Equal(seed.PersonPublicId, decision.PersonId);
        Assert.Equal("Juan actualizado Perez", decision.CurrentPersonName);
        Assert.Equal("revisor-historico", decision.DecidedByUsername);
        Assert.Equal(historicalObservation.DependencyRevision, decision.DependencyRevision);
        var persisted = await db.AccountDiscoveryExecutions.SingleAsync(x => x.PublicId == current.PublicId);
        Assert.Equal("[]", persisted.PersonInputsJson);
        Assert.Equal("[]", persisted.PersonCoverageJson);
        Assert.Equal(new string('E', 64), item.DependencyRevision);
    }
}
