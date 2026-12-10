using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationScopedCaptureSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RequestedCaptureCancellationDoesNotSavePendingChangesOrCreateFailure()
        => CheckCaptureInterruptionAsync(requested: true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnrequestedCaptureInterruptionRemainsATechnicalFailure()
        => CheckCaptureInterruptionAsync(requested: false);

    private static async Task CheckCaptureInterruptionAsync(bool requested)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (connector, account) = await SeedCancellationCaptureAsync(db);
        using var stopping = new CancellationTokenSource();
        async Task Interrupt()
        {
            // El cierre no debe guardar el cambio parcial ni depender de su versión vencida.
            account.Status = "Captured";
            await using var concurrent = fixture.CreateContext();
            var saved = await concurrent.Accounts.SingleAsync(x => x.Id == account.Id);
            saved.Status = "Concurrent";
            await concurrent.SaveChangesAsync();
            if (requested) stopping.Cancel();
            throw new OperationCanceledException("Interrupción de la lectura de prueba.", stopping.Token);
        }
        var capture = new ConnectorCaptureService(db, new FailingSqlReader(Interrupt), new PlainSecretProtector(),
            PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance);
        var scope = CertificationScope.All with { TechnicalPlatformIds = new HashSet<long> { account.TechnicalPlatformId } };
        if (requested)
            await Assert.ThrowsAsync<OperationCanceledException>(() => capture.PrepareCertificationEvidenceAsync(scope, stopping.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => capture.PrepareCertificationEvidenceAsync(scope, stopping.Token));

        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.SingleAsync();
        Assert.Equal(requested ? ConnectorRunStatuses.Cancelled : ConnectorRunStatuses.Failed, run.Status);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(requested ? 0 : 1, run.ErrorCount);
        Assert.Equal("Concurrent", (await verify.Accounts.SingleAsync()).Status);
        Assert.Empty(await verify.DetectedAccounts.ToArrayAsync());
        Assert.Equal(requested ? 0 : 1, await verify.ConnectorSyncErrors.CountAsync());
        if (requested)
        {
            Assert.Contains("Captura de evidencia cancelada", run.Summary);
            Assert.DoesNotContain(await verify.ConnectorRunLogs.ToListAsync(), log => log.Level == "Error");
            Assert.Equal(ConnectorRunStatuses.Cancelled, (await db.ConnectorRuns.SingleAsync()).Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CaptureCancellationDuringInitialLogClosesTheRegisteredRun()
        => CheckCaptureLogCancellationAsync(afterCompletion: false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CaptureCancellationAfterCommittedCompletionPreservesTheResult()
        => CheckCaptureLogCancellationAsync(afterCompletion: true);

    private static async Task CheckCaptureLogCancellationAsync(bool afterCompletion)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var stopping = new CancellationTokenSource();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new CaptureCancellationInterceptor(stopping, afterCompletion)).Options;
        await using var db = new SataxisDbContext(options);
        var (connector, _) = await SeedCancellationCaptureAsync(db, internalCapture: true);
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new PlainSecretProtector(),
            PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance,
            failureContextOptions: fixture.Options);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture.CaptureAsync(connector.PublicId,
            new RunConnectorRequest(false, "Cancelación de prueba"), stopping.Token));
        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.SingleAsync();
        Assert.Equal(afterCompletion ? ConnectorRunStatuses.Completed : ConnectorRunStatuses.Cancelled, run.Status);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(0, run.ErrorCount);
        Assert.Empty(await verify.ConnectorSyncErrors.ToArrayAsync());
        if (afterCompletion)
        {
            Assert.Equal(1, await verify.DetectedAccounts.CountAsync());
            Assert.DoesNotContain("cancelada", run.Summary, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<(Connector Connector, Account Account)> SeedCancellationCaptureAsync(
        SataxisDbContext db, bool internalCapture = false)
    {
        var platform = new TechnicalPlatform { Code = "CANCEL", Name = "Plataforma de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CANCEL", Name = "Conexión de prueba",
            TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "usuario" };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CANCEL", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = internalCapture ? "{\"mode\":\"TestData\"}" : "{}" };
        db.Add(connector);
        await db.SaveChangesAsync();
        return (connector, account);
    }

    private sealed class CaptureCancellationInterceptor(CancellationTokenSource stopping, bool afterCompletion) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!afterCompletion && !stopping.IsCancellationRequested && eventData.Context!.ChangeTracker
                .Entries<ConnectorRunLog>().Any(entry => entry.State == EntityState.Added))
            {
                stopping.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (afterCompletion && eventData.Context!.ChangeTracker.Entries<ConnectorRun>()
                .Any(entry => entry.Entity.Status == ConnectorRunStatuses.Completed)) stopping.Cancel();
            return ValueTask.FromResult(result);
        }
    }
}
