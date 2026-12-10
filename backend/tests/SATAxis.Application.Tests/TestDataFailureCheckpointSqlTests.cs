using SATAxis.Infrastructure.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TestDataFailureCheckpointSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailureCheckpointSurvivesAnUnrelatedStaleTrackedAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long accountId;
        await using (var seed = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "CHECKPOINT-PLATFORM", Name = "Plataforma" };
            seed.Add(platform);
            await seed.SaveChangesAsync();
            var account = new Account { TechnicalPlatformId = platform.Id, Username = "checkpoint-account" };
            seed.Add(account);
            await seed.SaveChangesAsync();
            accountId = account.Id;
        }

        await using (var db = fixture.CreateContext())
        {
            var service = new DefaultTestDataSet(db, null!, new AgileGovernanceStore(db),
                null!, null!, new ConfigurationBuilder().Build(), fixture.Options);
            var reporter = new StaleAccountFailureReporter(db, fixture, accountId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.LoadAsync("Prueba de fallo", reporter));
        }

        await using var verify = fixture.CreateContext();
        var parameters = await verify.SystemParameters.AsNoTracking()
            .Where(x => x.Key == "TestDataLoadState" || x.Key == "DemoDataManifest"
                || x.Key == "DemoDataLoaded" || x.Key == "DemoModeEnabled")
            .ToDictionaryAsync(x => x.Key, x => x.Value);
        Assert.Equal("Failed", parameters["TestDataLoadState"]);
        Assert.Equal("false", parameters["DemoDataLoaded"]);
        Assert.Equal("false", parameters["DemoModeEnabled"]);
        Assert.Contains("entities", parameters["DemoDataManifest"], StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ConcurrentChange", (await verify.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId)).Status);
    }

    private sealed class StaleAccountFailureReporter(
        SataxisDbContext db, PartialUpdateSqlFixture fixture, long accountId) : ITestDataProgressReporter
    {
        public async Task ReportAsync(TestDataProgressUpdate update, CancellationToken cancellationToken = default)
        {
            if (update.Percent != 12) return;
            var stale = await db.Accounts.SingleAsync(x => x.Id == accountId, cancellationToken);
            stale.Status = "PendingChange";
            await using var other = fixture.CreateContext();
            var current = await other.Accounts.SingleAsync(x => x.Id == accountId, cancellationToken);
            current.Status = "ConcurrentChange";
            await other.SaveChangesAsync(cancellationToken);
            throw new InvalidOperationException("Fallo de carga inyectado después del checkpoint inicial.");
        }

        public Task CheckpointAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
