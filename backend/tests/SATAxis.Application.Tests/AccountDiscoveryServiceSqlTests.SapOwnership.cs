using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData("NaturalKeyVerified", false, true)]
    [InlineData("Conflict", false, false)]
    [InlineData("NaturalKeyVerified", true, false)]
    public async Task SapNamingAmbiguityKeepsOnlyTheKnownOwnerInTheCurrentScope(
        string status, bool changedScope, bool expectedOwner)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person);
        await using var db = fixture.CreateContext();
        await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var link = await db.AccountTechnicalConnections.SingleAsync();
        link.ResolutionStatus = status;
        if (changedScope) link.ExternalScope = "destino-anterior";
        var other = new Person { FirstName = "José", LastName = "Perez", EmployeeNumber = "OTRO-SAP" };
        db.Add(other); await db.SaveChangesAsync();
        var previousRun = await db.CertificationCampaignRuns.SingleAsync(x => x.Id == seed.Run);
        var run = new CertificationCampaignRun { CertificationCampaignId = previousRun.CertificationCampaignId,
            RunNumber = "SAP-TITULAR-" + Guid.NewGuid().ToString("N") };
        db.Add(run); await db.SaveChangesAsync();
        await SapDiscoveryService(db).PrepareAsync(run.Id, [seed.Person, other.Id],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var execution = await db.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == run.Id);
        var observation = await db.AccountDiscoveryObservations.SingleAsync(x => x.AccountDiscoveryExecutionId == execution.Id
            && x.AccountName == "JPEREZ");
        Assert.Equal(expectedOwner ? "Applied" : "Ambiguous", observation.Status);
        Assert.Equal(expectedOwner ? seed.Person : (long?)null, observation.PersonId);
        Assert.Equal(seed.Person, (await db.Accounts.SingleAsync()).PersonId);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }
}
