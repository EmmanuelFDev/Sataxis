using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveryDeadlockRetryKeepsCampaignAndObservationTracked()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
            await setup.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.EvaluationRetryProbe (Id int PRIMARY KEY, Value int NOT NULL); INSERT dbo.EvaluationRetryProbe VALUES (1,0),(2,0);");
        var failure = new SqlDeadlockOnce(afterItemsSaved: false, duringDiscovery: true);
        await using (var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(failure).Options))
        {
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }

        Assert.True(failure.Injected);
        Assert.Equal(1205, failure.SqlErrorNumber);
        await using var verify = fixture.CreateContext();
        var campaignInternalId = await verify.CertificationCampaigns.Where(x => x.PublicId == campaignId)
            .Select(x => x.Id).SingleAsync();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x =>
            x.CertificationCampaignId == campaignInternalId && x.Id != seed.Run);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal("Complete", (await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
        Assert.Equal("Uncatalogued", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
        Assert.Contains(await verify.CertificationCampaignEvents.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync(),
            x => x.Stage == "ScopeResolved");
        Assert.Single(await verify.CertificationCampaigns.Where(x => x.PublicId == campaignId).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task EvaluationRetriesAfterSqlDeadlockWithoutReinsertingExistingPeople()
        => VerifyEvaluationRetryAsync(afterItemsSaved: false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task EvaluationRetriesAfterCompletionSaveFailureWithoutDuplicatingItemsOrLosingRunSummary()
        => VerifyEvaluationRetryAsync(afterItemsSaved: true);

    private static async Task VerifyEvaluationRetryAsync(bool afterItemsSaved)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
            await setup.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.EvaluationRetryProbe (Id int PRIMARY KEY, Value int NOT NULL); INSERT dbo.EvaluationRetryProbe VALUES (1,0),(2,0);");
        var failure = new SqlDeadlockOnce(afterItemsSaved);
        await using (var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(failure).Options))
        {
            // La ejecución real comparte el contexto con Personas ya leídas durante el descubrimiento.
            await db.Persons.LoadAsync();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            var service = new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db));
            await service.ExecuteAsync(campaignId, "Manual");
        }

        Assert.True(failure.Injected);
        Assert.Equal(1205, failure.SqlErrorNumber);
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.Persons.ToArrayAsync());
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        var item = Assert.Single(await verify.CertificationItems.ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.Excess, item.AccessComparisonResult);
        Assert.Equal(seed.Person, item.PersonId);
        Assert.Single(await verify.AccessDeviations.ToArrayAsync());
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id == item.CertificationCampaignRunId);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal(1, run.TotalItems);
        Assert.Equal(1, run.ExcessCount);
        var campaign = await verify.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
        Assert.Equal(run.Status, campaign.LastExecutionStatus);
        Assert.Equal(run.SummaryJson, campaign.LastExecutionSummaryJson);
        Assert.Equal(2, await verify.CertificationCampaignRuns.CountAsync());
        Assert.Single(await verify.CertificationCampaignEvents.Where(x => x.CertificationCampaignRunId == run.Id
            && x.Stage.StartsWith("EvaluationCompleted")).ToArrayAsync());
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.SingleAsync()).Status);
        Assert.Single(await verify.AccountDiscoveryExecutions.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    private sealed class SqlDeadlockOnce(bool afterItemsSaved, bool duringDiscovery = false) : SaveChangesInterceptor
    {
        public bool Injected { get; private set; }
        public int? SqlErrorNumber { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            var targetSave = duringDiscovery
                ? db.ChangeTracker.Entries<AccountDiscoveryObservation>().Any(x => x.State == EntityState.Modified
                    && x.Entity.Status == "Uncatalogued")
                : afterItemsSaved
                ? db.ChangeTracker.Entries<CertificationCampaignEvent>().Any(x => x.State == EntityState.Added
                    && x.Entity.Stage.StartsWith("EvaluationCompleted", StringComparison.Ordinal))
                : db.ChangeTracker.Entries<CertificationItem>().Any(x => x.State == EntityState.Added);
            if (Injected || !targetSave) return result;
            Injected = true;
            Assert.NotNull(db.Database.CurrentTransaction);
            // Dos transacciones toman filas en orden inverso. La evaluación es siempre la víctima.
            // La tabla pertenece exclusivamente a la base temporal de este caso.
            await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW; UPDATE dbo.EvaluationRetryProbe SET Value=Value+1 WHERE Id=1;", cancellationToken);
            await using var competitor = new SqlConnection(db.Database.GetConnectionString());
            await competitor.OpenAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await competitor.BeginTransactionAsync(cancellationToken);
            await using var command = competitor.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 30;
            command.CommandText = "SET DEADLOCK_PRIORITY HIGH; UPDATE dbo.EvaluationRetryProbe SET Value=Value+1 WHERE Id=2;";
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "UPDATE dbo.EvaluationRetryProbe SET Value=Value+1 WHERE Id=1;";
            var competingUpdate = command.ExecuteNonQueryAsync(cancellationToken);
            try
            {
                await db.Database.ExecuteSqlRawAsync("UPDATE dbo.EvaluationRetryProbe SET Value=Value+1 WHERE Id=2;", cancellationToken);
            }
            catch (SqlException exception)
            {
                SqlErrorNumber = exception.Number;
                throw;
            }
            finally
            {
                await competingUpdate;
                await transaction.RollbackAsync(CancellationToken.None);
            }
            throw new InvalidOperationException("SQL Server no emitió el error esperado por la prueba.");
        }
    }
}
