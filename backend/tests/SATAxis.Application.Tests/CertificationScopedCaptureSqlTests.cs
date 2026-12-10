using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationScopedCaptureSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedCaptureIsRecordedWhenTrackedAccountHasStaleRowVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "FAILURE-PLATFORM", Name = "Plataforma de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "FAILURE-CONNECTION", Name = "Conexión de prueba",
            TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer
        };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "usuario" };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "FAILURE-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id
        };
        db.Add(connector);
        await db.SaveChangesAsync();

        async Task ChangeAccountThenFailAsync()
        {
            account.Status = "Captured";
            await using var other = fixture.CreateContext();
            var concurrentAccount = await other.Accounts.SingleAsync(x => x.Id == account.Id);
            concurrentAccount.Status = "Concurrent";
            await other.SaveChangesAsync();
            await db.SaveChangesAsync();
        }

        var capture = new ConnectorCaptureService(db, new FailingSqlReader(ChangeAccountThenFailAsync),
            new PlainSecretProtector(), PartialUpdateSqlFixture.Audit(db),
            NullLogger<ConnectorCaptureService>.Instance, failureContextOptions: fixture.Options);
        var scope = CertificationScope.All with
        {
            TechnicalPlatformIds = new HashSet<long> { platform.Id }
        };
        var preparation = await capture.PrepareCertificationEvidenceAsync(scope);
        Assert.False(preparation.Succeeded);
        Assert.Contains(preparation.Errors, error => error.Contains("cambio simultáneo", StringComparison.OrdinalIgnoreCase));
        var source = Assert.Single(preparation.Sources);
        Assert.Equal(connector.PublicId, source.ConnectorId);
        Assert.Equal(ConnectorRunStatuses.Failed, source.Status);
        Assert.False(db.ChangeTracker.HasChanges());

        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.AsNoTracking().SingleAsync(x => x.ConnectorId == connector.Id);
        Assert.Equal(ConnectorRunStatuses.Failed, run.Status);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(1, run.ErrorCount);
        Assert.Contains("cambio simultáneo", run.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Concurrent", await verify.Accounts.AsNoTracking()
            .Where(x => x.Id == account.Id).Select(x => x.Status).SingleAsync());
        Assert.Contains(await verify.ConnectorSyncErrors.AsNoTracking()
            .Where(x => x.ConnectorRunId == run.Id).ToListAsync(), x => x.Code == "CAPTURE_FAILED");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationReadsOnlyFrozenTargetsAndEmptyTargetsNeverExpand()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SCOPED-PLATFORM", Name = "Plataforma de prueba" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "SCOPED-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "SCOPED-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"mode\":\"TestData\"}"
        };
        var julian = new Account { TechnicalPlatformId = platform.Id, Username = "julian" };
        var maria = new Account { TechnicalPlatformId = platform.Id, Username = "maria" };
        db.AddRange(connector, julian, maria);
        await db.SaveChangesAsync();
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new PlainSecretProtector(),
            PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance);
        var scope = CertificationScope.All with
        {
            AccountIds = new HashSet<long> { julian.Id },
            TechnicalPlatformIds = new HashSet<long> { platform.Id }
        };

        var progress = new List<(int Current, int Total)>();
        Task RecordProgress(int current, int total, CancellationToken _) { progress.Add((current, total)); return Task.CompletedTask; }
        var result = await capture.PrepareCertificationEvidenceAsync(scope, populationResolved: true, progressCallback: RecordProgress);
        Assert.Equal(new[] { (0, 1), (1, 1) }, progress);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        var source = Assert.Single(result.Sources);
        Assert.Equal(1, source.AccountCount);
        Assert.Equal(1, source.TargetAccountCount);
        var runId = await db.ConnectorRuns.AsNoTracking().Where(x => x.PublicId == source.RunId).Select(x => x.Id).SingleAsync();
        var captured = await db.DetectedAccounts.AsNoTracking().Where(x => x.ConnectorRunId == runId)
            .Select(x => x.AccountId).ToArrayAsync();
        Assert.Equal(new long?[] { julian.Id }, captured);

        var runsBeforeEmpty = await db.ConnectorRuns.CountAsync();
        progress.Clear();
        var empty = await capture.PrepareCertificationEvidenceAsync(scope with { AccountIds = new HashSet<long>() },
            populationResolved: true, progressCallback: RecordProgress);
        Assert.Equal(new[] { (0, 1), (1, 1) }, progress);
        Assert.True(empty.Succeeded);
        Assert.Empty(empty.Warnings);
        var noTargets = Assert.Single(empty.Sources);
        Assert.Null(noTargets.RunId);
        Assert.Equal(0, noTargets.TargetAccountCount);
        Assert.False(CertificationEvidenceSourceEvaluator.RequiresRetry(noTargets));
        Assert.Equal(runsBeforeEmpty, await db.ConnectorRuns.CountAsync());

        progress.Clear();
        var unavailable = await capture.PrepareCertificationEvidenceAsync(scope with { AccountIds = new HashSet<long>() },
            new HashSet<Guid> { connector.PublicId, Guid.NewGuid() }, populationResolved: true, progressCallback: RecordProgress);
        Assert.False(unavailable.Succeeded);
        Assert.Equal(2, unavailable.Sources.Count);
        Assert.Equal(new[] { (0, 2), (1, 2), (2, 2) }, progress);
        Assert.Equal(runsBeforeEmpty, await db.ConnectorRuns.CountAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => capture.PrepareCertificationEvidenceAsync(
            scope with { AccountIds = new HashSet<long>() }, populationResolved: true,
            progressCallback: (current, _, _) => current > 0 ? throw new InvalidOperationException("Fallo del canal de progreso") : Task.CompletedTask));

        var noDestination = await capture.PrepareCertificationEvidenceAsync(scope with
        {
            AccountIds = new HashSet<long>(),
            TechnicalPlatformIds = new HashSet<long>()
        }, populationResolved: true);
        Assert.Empty(noDestination.Sources);
        Assert.Equal(runsBeforeEmpty, await db.ConnectorRuns.CountAsync());

        await using (var blockingConnection = new SqlConnection(db.Database.GetConnectionString()))
        {
            await blockingConnection.OpenAsync();
            await using var command = blockingConnection.CreateCommand();
            command.CommandText = "EXEC sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive', @LockOwner='Session';";
            command.Parameters.AddWithValue("@resource", $"SATAxis:ConnectorCapture:{connector.Id}");
            await command.ExecuteNonQueryAsync();

            var pending = capture.CaptureAsync(connector.PublicId, new RunConnectorRequest(false, "Prueba de inventario completo"));
            await Task.Delay(250);
            var remainedQueued = !pending.IsCompleted;
            await using var otherContext = fixture.CreateContext();
            var runsWhileLocked = await otherContext.ConnectorRuns.CountAsync();
            command.CommandText = "EXEC sys.sp_releaseapplock @Resource=@resource, @LockOwner='Session';";
            await command.ExecuteNonQueryAsync();
            await blockingConnection.DisposeAsync();
            var full = await pending;
            Assert.True(remainedQueued);
            Assert.Equal(runsBeforeEmpty, runsWhileLocked);
            Assert.NotNull(full);
            Assert.Equal(2, full.AccountCount);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationEvidenceDoesNotIncludeUnassociatedConnectorsOnTheSamePlatform()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "P", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "A", Name = "Aplicación" };
        var emptyApplication = new BusinessApplication { Code = "EMPTY", Name = "Sin Conectores" };
        db.AddRange(platform, application, emptyApplication);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "T", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var selected = new Connector { Code = "SELECTED", Name = "Asociado", TechnicalConnectionId = connection.Id };
        var unrelated = new Connector { Code = "OTHER", Name = "Ajeno", TechnicalConnectionId = connection.Id };
        db.AddRange(selected, unrelated);
        await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = selected.Id });
        await db.SaveChangesAsync();
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new PlainSecretProtector(),
            PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance);
        // Población vacía: acredita la selección SQL de destinos sin contactar sistemas externos.
        var scope = CertificationScope.All with { BusinessApplicationIds = new HashSet<long> { application.Id } };
        var result = await capture.PrepareCertificationEvidenceAsync(scope, populationResolved: true);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(selected.PublicId, Assert.Single(result.Sources).ConnectorId);
        Assert.Empty(await db.ConnectorRuns.ToListAsync());

        var empty = await capture.PrepareCertificationEvidenceAsync(scope with
            { BusinessApplicationIds = new HashSet<long> { emptyApplication.Id } }, populationResolved: true);
        Assert.False(empty.Succeeded);
        Assert.Empty(empty.Sources);
        Assert.Contains(empty.Errors, error => error.Contains("no tiene un conector", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class PlainSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? plainText) => plainText ?? string.Empty;
        public string Unprotect(string? protectedOrPlainText) => protectedOrPlainText ?? string.Empty;
    }

    private sealed class FailingSqlReader(Func<Task> beforeFailure) : IExternalSqlReadService
    {
        public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExternalSqlPreviewResult([], "Prueba", "Prueba", []));

        public async Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(string configurationJson,
            CancellationToken cancellationToken = default)
        {
            await beforeFailure();
            throw new InvalidOperationException("La lectura SQL falló en la prueba.");
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson, IReadOnlyCollection<string> externalAccountIds,
            CancellationToken cancellationToken = default) =>
            ReadAccessesAsync(configurationJson, cancellationToken);
    }
}
