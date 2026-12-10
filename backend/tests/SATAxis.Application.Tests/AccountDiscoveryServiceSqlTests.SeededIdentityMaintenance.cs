using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaptureRevalidatesSeededIdentityAndPreservesHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, CancellationToken.None);
        // El límite corresponde a la operación, no a crear el esquema temporal.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        await ChangeMaintenanceAddressAsync(fixture, ct);
        using var performance = new CertificationPerformanceSession(Guid.NewGuid(), null);
        await using (var db = fixture.CreateContext())
            Assert.Equal("1", await ResolveMaintenanceAccountAsync(db, seed.Application, ct));
        var report = performance.Finish(Guid.NewGuid(), "Completada");
        foreach (var phase in new[] { "revalidacion", "revalidacion.registro", "revalidacion.lecturas", "guardado" })
            Assert.Equal(0, Assert.Single(report.Measurements.Where(x => x.Phase == "identidad.persistencia." + phase)).InterruptedInvocations);
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.NotEqual(seed.Scope, saved.ExternalScope);
        Assert.Equal("Verified", saved.ResolutionStatus);
        var history = Assert.Single(JsonNode.Parse(saved.ResolutionEvidenceJson)!["maintenanceHistory"]!.AsArray())!;
        Assert.Equal(seed.Scope, history["externalScope"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(seed.Evidence), history["evidence"]));
        Assert.Single(await verify.Accounts.ToArrayAsync(ct));
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCaptureRejectsTheSameSeededKeyFromAnotherTable()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, CancellationToken.None);
        // El límite corresponde a la operación, no a crear el esquema temporal.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("SELECT * INTO dbo.OtherUsers FROM dbo.DiscoveryUsers;", ct);
            var connector = await db.Connectors.SingleAsync(ct);
            var config = JsonNode.Parse(connector.OperationalConfigurationJson)!; config["accountTable"] = "OtherUsers";
            connector.OperationalConfigurationJson = config.ToJsonString(); await db.SaveChangesAsync(ct);
        }
        await using (var db = fixture.CreateContext()) Assert.Null(await ResolveMaintenanceAccountAsync(db, seed.Application, ct));
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.Equal(seed.Version, saved.RowVersion); Assert.Equal(seed.Scope, saved.ExternalScope);
        Assert.Equal(seed.Evidence, saved.ResolutionEvidenceJson);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveryRevalidatesSeededIdentityWithoutRewritingHistoricalEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, CancellationToken.None);
        // El límite corresponde a la operación, no a crear el esquema temporal.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        string history; long historicalRun;
        await using (var db = fixture.CreateContext())
        {
            var run = new CertificationCampaignRun { CertificationCampaignId = (await db.CertificationCampaigns.SingleAsync(ct)).Id, RunNumber = "HISTORICA" };
            db.Add(run); await db.SaveChangesAsync(ct); historicalRun = run.Id;
            var execution = new AccountDiscoveryExecution { CertificationCampaignRunId = run.Id, ConnectorId = seed.Connector,
                ExternalScope = seed.Scope, ExternalAccountIdType = "SqlTableKey", Status = "Complete", EnumerationComplete = true,
                EnumeratedCount = 1, ComparedCount = 1, FinishedAt = DateTimeOffset.UtcNow };
            db.Add(execution); await db.SaveChangesAsync(ct);
            db.Add(new AccountDiscoveryObservation { AccountDiscoveryExecutionId = execution.Id, ExternalAccountId = "1",
                AccountName = "nova\\jperez", AccountId = (await db.Accounts.SingleAsync(ct)).Id, PersonId = seed.Person, Status = "Applied" });
            await db.SaveChangesAsync(ct);
            history = await MaintenanceHistorySnapshotAsync(db, historicalRun, ct);
        }
        await ChangeMaintenanceAddressAsync(fixture, ct);
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, ct);
            Assert.Equal("Complete", Assert.Single(result.Coverage).Status); Assert.Single(result.AccountIds);
            Assert.Empty((await Service(db).RevalidateAsync(seed.Run, false, ct)).InvalidAccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(history, await MaintenanceHistorySnapshotAsync(verify, historicalRun, ct));
        Assert.Equal(2, await verify.AccountDiscoveryObservations.CountAsync(x => x.Status == "Applied", ct));
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.NotEqual(seed.Scope, saved.ExternalScope);
        Assert.Single(JsonNode.Parse(saved.ResolutionEvidenceJson)!["maintenanceHistory"]!.AsArray());
        Assert.Single(await verify.Accounts.ToArrayAsync(ct)); Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveryKeepsUnprovenSeededIdentityBlockedWithoutCreatingAnExcess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, CancellationToken.None);
        // El límite corresponde a la operación, no a crear el esquema temporal.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        await using (var db = fixture.CreateContext())
        {
            var identity = await db.AccountTechnicalConnections.SingleAsync(ct);
            identity.ResolutionEvidenceJson = "{\"evidenciaAnterior\":true}"; await db.SaveChangesAsync(ct);
        }
        await ChangeMaintenanceAddressAsync(fixture, ct);
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, ct);
            Assert.Equal("ExternalIdentityChanged", Assert.Single(result.Coverage).Status);
            Assert.Empty(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("ExternalIdentityChanged", (await verify.AccountDiscoveryObservations.SingleAsync(ct)).Status);
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.Equal(seed.Scope, saved.ExternalScope); Assert.Equal("{\"evidenciaAnterior\":true}", saved.ResolutionEvidenceJson);
        Assert.Empty(await verify.AccessDeviations.ToArrayAsync(ct)); Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlRevalidationOfSeededIdentityPreservesAConcurrentWrite()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = deadline.Token;
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(ct);
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, ct);
        await ChangeMaintenanceAddressAsync(fixture, ct);
        var gate = new IdentityMaintenanceGate();
        using var performance = new CertificationPerformanceSession(Guid.NewGuid(), null);
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        var resolving = ResolveMaintenanceAccountAsync(pending, seed.Application, ct);
        try
        {
            await gate.Entered.Task.WaitAsync(ct);
            await using var other = fixture.CreateContext();
            var identity = await other.AccountTechnicalConnections.SingleAsync(ct);
            identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict;
            identity.ResolutionEvidenceJson = "{\"escrituraConcurrente\":true}";
            await other.SaveChangesAsync(ct);
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Null(await resolving);
        var report = performance.Finish(Guid.NewGuid(), "Completada");
        Assert.Contains(report.Measurements, x => x.Phase == "identidad.persistencia.revalidacion" && x.InterruptedInvocations == 0);
        Assert.DoesNotContain(report.Measurements, x => x.Phase == "identidad.persistencia.guardado");
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.Equal("Conflict", saved.ResolutionStatus); Assert.Equal("{\"escrituraConcurrente\":true}", saved.ResolutionEvidenceJson);
        Assert.Equal(seed.Scope, saved.ExternalScope); Assert.NotEqual(seed.Version, saved.RowVersion);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    private static async Task<string> MaintenanceHistorySnapshotAsync(SataxisDbContext db, long run, CancellationToken ct)
        => JsonSerializer.Serialize(new
        {
            Execution = await db.AccountDiscoveryExecutions.AsNoTracking().SingleAsync(x => x.CertificationCampaignRunId == run, ct),
            Observations = await db.AccountDiscoveryObservations.AsNoTracking().Where(x => x.AccountDiscoveryExecution!.CertificationCampaignRunId == run).ToArrayAsync(ct)
        });

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlRevalidationDiscardsAnObservationWhenConfigurationChangesConcurrently()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedVerifiedMaintenanceIdentityAsync(fixture, CancellationToken.None);
        // El límite corresponde a la operación, no a crear el esquema temporal.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        await ChangeMaintenanceAddressAsync(fixture, ct);
        var gate = new IdentityMaintenanceGate();
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        var resolving = ResolveMaintenanceAccountAsync(pending, seed.Application, ct);
        try
        {
            await gate.Entered.Task.WaitAsync(ct);
            await using var other = fixture.CreateContext();
            var connector = await other.Connectors.SingleAsync(ct);
            var configuration = JsonNode.Parse(connector.OperationalConfigurationJson)!;
            configuration["accountTable"] = "OtraTablaPosteriorALaLectura";
            connector.OperationalConfigurationJson = configuration.ToJsonString();
            await other.SaveChangesAsync(ct);
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Null(await resolving);
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccountTechnicalConnections.SingleAsync(ct);
        Assert.Equal(seed.Version, saved.RowVersion); Assert.Equal(seed.Scope, saved.ExternalScope);
        Assert.Equal(seed.Evidence, saved.ResolutionEvidenceJson);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync(ct));
    }

    private static async Task<(long Person, long Connector, long Application, long Run, string Scope, string Evidence, byte[] Version)>
        SeedVerifiedMaintenanceIdentityAsync(PartialUpdateSqlFixture fixture, CancellationToken ct)
    {
        var seed = await SeedAsync(fixture, ct: ct);
        ct.ThrowIfCancellationRequested();
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.SingleAsync(ct);
        var account = new Account { PersonId = seed.Person, Username = "nova\\jperez", TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.Add(account); await db.SaveChangesAsync(ct);
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync(ct);
        var configuration = JsonSerializer.Deserialize<JsonElement>(connector.OperationalConfigurationJson).EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ToString());
        var proof = await AccountIdentityContinuity.ReadSqlProofAsync(sql, configuration, ct);
        Assert.NotEqual("{}", proof);
        var scope = ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope;
        var evidence = JsonSerializer.Serialize(new { continuity = JsonSerializer.Deserialize<JsonElement>(proof), matchCount = 1 });
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
            ExternalAccountId = "1", ExternalAccountIdType = "SqlTableKey", ExternalScope = scope, ObservedAccountName = account.Username,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified, ResolutionEvidenceJson = evidence };
        db.Add(identity); await db.SaveChangesAsync(ct);
        return (seed.Person, seed.Connector, seed.Application, seed.Run, scope, evidence, identity.RowVersion.ToArray());
    }
    private static async Task ChangeMaintenanceAddressAsync(PartialUpdateSqlFixture fixture, CancellationToken ct = default)
    {
        await using var db = fixture.CreateContext(); var connection = await db.TechnicalConnections.SingleAsync(ct);
        var builder = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        builder.DataSource = builder.DataSource == "localhost" ? "." : "localhost";
        connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = builder.ConnectionString });
        await db.SaveChangesAsync(ct);
    }

    private static async Task<string?> ResolveMaintenanceAccountAsync(SataxisDbContext db, long application, CancellationToken ct = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), new TestProtector());
        return await service.ResolveSqlAccountIdForCaptureAsync(await db.Accounts.SingleAsync(deadline.Token),
            await db.Connectors.SingleAsync(deadline.Token), application, deadline.Token);
    }

    private sealed class IdentityMaintenanceGate : DbCommandInterceptor
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal))
            { Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); }
            return result;
        }
    }
}
