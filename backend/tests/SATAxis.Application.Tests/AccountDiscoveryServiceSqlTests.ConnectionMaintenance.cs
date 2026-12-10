using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationCanReadAfterCorrectingSqlDestinationWithoutRewritingFailedEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        Guid connectionId;
        string server;
        string database;
        await using (var setup = fixture.CreateContext())
        {
            var connection = await setup.TechnicalConnections.SingleAsync();
            var destination = new SqlConnectionStringBuilder(setup.Database.GetDbConnection().ConnectionString);
            server = destination.DataSource;
            database = destination.InitialCatalog;
            connectionId = connection.PublicId;
            connection.ConfigurationJson = JsonSerializer.Serialize(new
            {
                sqlServer = "tcp:127.0.0.1,1", sqlDatabase = database,
                sqlIntegratedSecurity = true, sqlEncrypt = false, sqlConnectTimeout = 5
            });
            await setup.SaveChangesAsync();
        }
        await using (var first = fixture.CreateContext())
            await ExecuteCertificationAsync(first, campaignId);

        long firstRunId;
        string firstItems;
        byte[] firstVersion;
        await using (var before = fixture.CreateContext())
        {
            var run = await before.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
            firstRunId = run.Id;
            firstVersion = run.RowVersion.ToArray();
            var items = await before.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).OrderBy(x => x.Id).ToArrayAsync();
            Assert.NotEmpty(items);
            Assert.All(items, item => Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult));
            firstItems = JsonSerializer.Serialize(items);
            Assert.Empty(await before.AccessRemediationTasks.ToArrayAsync());
        }

        await using (var edit = fixture.CreateContext())
            await ApplyGovernedSqlDestinationAsync(edit, connectionId, server, database);
        await using (var second = fixture.CreateContext())
            await ExecuteCertificationAsync(second, campaignId);

        await using var verify = fixture.CreateContext();
        var savedFirst = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id == firstRunId);
        Assert.Equal(firstVersion, savedFirst.RowVersion);
        Assert.Equal(firstItems, JsonSerializer.Serialize(await verify.CertificationItems
            .Where(x => x.CertificationCampaignRunId == firstRunId).OrderBy(x => x.Id).ToArrayAsync()));
        var secondRun = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run && x.Id != firstRunId);
        var secondItems = await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == secondRun.Id).ToArrayAsync();
        Assert.Contains(secondItems, item => item.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
        Assert.DoesNotContain(secondItems, item => item.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
        Assert.Single(await verify.TechnicalAccessResources.ToArrayAsync());
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    private static async Task ApplyGovernedSqlDestinationAsync(SATAxis.Infrastructure.Data.SataxisDbContext db,
        Guid connectionId, string server, string database)
    {
        var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == connectionId);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new TechnicalConnectionConsoleApplicationService(db, new TestProtector(), audit,
            modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit));
        var result = await service.PatchAsync(connectionId, JsonSerializer.SerializeToElement(new
        {
            rowVersion = connection.RowVersion,
            changes = new { configuration = new { sqlServer = server, sqlDatabase = database,
                sqlIntegratedSecurity = true, sqlEncrypt = false } }
        }));
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        var publicTaskId = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("governedTask").GetProperty("id").GetGuid();
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == publicTaskId);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyModelChangeByInternalTaskIdAsync(task.Id);
        task.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }
}
