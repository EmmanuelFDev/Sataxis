using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationRunPublicationSqlTests
{
    private readonly ITestOutputHelper _output;

    public CertificationRunPublicationSqlTests(ITestOutputHelper output) => _output = output;

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PerformanceReportIsSavedAfterCommitWithRealQueueProgressAndIndependentContext()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        const string worker = "worker-medicion";
        long queueId;
        Guid queuePublicId;
        await using (var seed = fixture.CreateContext())
        {
            var queue = new ExecutionQueueItem
            {
                QueueName = "certification", JobType = CertificationCampaignQueueJobTypes.Execute,
                Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker,
                StartedAt = DateTimeOffset.UtcNow, LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
            };
            seed.Add(queue);
            await seed.SaveChangesAsync();
            queueId = queue.Id;
            queuePublicId = queue.PublicId;
        }
        var barrier = new PackageSaveBarrier();
        await using var executor = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(barrier).Options);
        var progress = new List<int>();
        var execution = CreateService(executor, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL",
            executionQueueItemPublicId: queuePublicId,
            progressCallback: async (update, token) =>
            {
                await using var runtime = fixture.CreateContext();
                var saved = await new ExecutionQueueService(runtime).UpdateOwnedProgressByInternalIdAsync(
                    queueId, worker, TimeSpan.FromMinutes(10),
                    new(update.Percent, update.Current, update.Total, update.Message), token);
                Assert.NotNull(saved);
                progress.Add(update.Percent);
            });
        try
        {
            await barrier.WaitAsync();
            Assert.NotNull(executor.Database.CurrentTransaction);
            Assert.DoesNotContain(executor.ChangeTracker.Entries<CertificationCampaignEvent>(),
                x => x.Entity.Stage == CertificationPerformanceWriter.EventStage);
            await using var runtime = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await new ExecutionQueueService(runtime).HeartbeatByInternalIdAsync(
                queueId, worker, TimeSpan.FromMinutes(10), timeout.Token);
        }
        finally { barrier.Release(); }
        var result = await execution;
        Assert.Null(executor.Database.CurrentTransaction);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, result.Run.Status);
        Assert.Equal(99, progress.Last());
        Assert.DoesNotContain(100, progress);
        Assert.All(progress.Zip(progress.Skip(1)), pair => Assert.True(pair.Second >= pair.First));
        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        var report = await ReadPerformanceAsync(verify, run.Id);
        _output.WriteLine("Medición de la corrida SQL aislada: " + JsonSerializer.Serialize(report));
        Assert.Equal(campaignId, report.CampaignId);
        Assert.Equal(run.PublicId, report.RunId);
        Assert.Equal(queuePublicId, report.ExecutionQueueItemPublicId);
        Assert.Equal("Completada", report.Outcome);
        var stages = report.Measurements.Where(x => x.Phase.StartsWith("etapa.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(7, stages.Length);
        Assert.All(stages, stage => Assert.Equal(0, stage.InterruptedInvocations));
        Assert.InRange(stages.Sum(x => x.ElapsedMilliseconds), 0, report.ElapsedMilliseconds);
        Assert.Contains(report.Measurements, x => x.Phase == "progreso.publicacion" && x.Invocations == progress.Count);
        Assert.Contains(report.Measurements, x => x.Phase == "cierre.paqueteysellado");
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
        var savedQueue = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == queueId);
        Assert.Equal(worker, savedQueue.LockedByWorkerName);
        Assert.Equal(99, savedQueue.ProgressPercent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancelledCertificationRecordsInterruptedCaptureWithoutReplacingCancellation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        using var cancellation = new CancellationTokenSource();
        var original = new OperationCanceledException("Cancelación controlada", cancellation.Token);
        await using var db = fixture.CreateContext();
        var capture = new EmptyCapture(() => { cancellation.Cancel(); throw original; });
        var actual = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CreateService(db, capture).ExecuteAsync(campaignId, "Prueba SQL", cancellation.Token));
        Assert.Same(original, actual);
        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
        Assert.Equal(CertificationCampaignRunStatuses.Cancelled, run.Status);
        Assert.False(await verify.CertificationEvidencePackages.AnyAsync(x => x.CertificationCampaignRunId == run.Id));
        var report = await ReadPerformanceAsync(verify, run.Id);
        Assert.Equal("Cancelada", report.Outcome);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "etapa.captura").InterruptedInvocations);
        Assert.DoesNotContain(report.Measurements, x => x.Phase == "etapa.hechos");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiagnosticFailureLeavesTheSealedResultAndLogsOnlySafeFailureType()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        await using var db = fixture.CreateContext();
        var entity = db.Model.FindEntityType(typeof(CertificationCampaignEvent))!;
        // Identificadores del modelo, escapados; no hay datos ni configuración externa.
        var table = $"[{entity.GetSchema()!.Replace("]", "]]")}].[{entity.GetTableName()!.Replace("]", "]]")}]";
        var constraintSql = $"ALTER TABLE {table} ADD CONSTRAINT [CK_dato-confidencial-de-prueba] CHECK ([Stage] <> 'PerformanceMeasured')";
        await db.Database.ExecuteSqlRawAsync(constraintSql);
        var logger = new PerformanceLogger();
        var service = new CertificationCampaignApplicationService(db, new(), PartialUpdateSqlFixture.Audit(db),
            new EmptyCapture(), null!, PartialUpdateSqlFixture.CurrentUser(), performanceLogger: logger);
        var result = await service.ExecuteAsync(campaignId, "Prueba SQL");
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, result.Run.Status);
        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
        Assert.False(await verify.CertificationCampaignEvents.AnyAsync(x => x.CertificationCampaignRunId == run.Id
            && x.Stage == CertificationPerformanceWriter.EventStage));
        Assert.Contains(logger.Messages, x => x.Contains("No se pudo guardar la medición", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, x => x.Contains("dato-confidencial-de-prueba", StringComparison.Ordinal));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiagnosticWriterRefusesAnOpenTransactionAndDoesNotFlushPendingBusinessChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        await using var business = fixture.CreateContext();
        var result = await CreateService(business, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL");
        var run = await business.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        var campaign = await business.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
        var originalName = campaign.Name;
        campaign.Name = "Cambio pendiente que la medición no debe guardar";
        using var session = new CertificationPerformanceSession(campaignId, null);
        var report = session.Finish(run.PublicId, "Completada");
        await business.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await business.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.False(await CertificationPerformanceWriter.TryWriteAsync(business, campaign.Id, run.Id,
                report, NullLogger.Instance));
            await transaction.RollbackAsync();
        });
        Assert.True(await CertificationPerformanceWriter.TryWriteAsync(business, campaign.Id, run.Id,
            report, NullLogger.Instance));
        await using var verify = fixture.CreateContext();
        Assert.Equal(originalName, (await verify.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id)).Name);
        Assert.Equal("Cambio pendiente que la medición no debe guardar", campaign.Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BlockedDiagnosticWriteTimesOutWithoutHoldingTheWorkerReservationOrChangingTheResult()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        await using var business = fixture.CreateContext();
        var result = await CreateService(business, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL");
        var run = await business.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        var queue = new ExecutionQueueItem
        {
            QueueName = "certification", JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "worker-medicion",
            StartedAt = DateTimeOffset.UtcNow, LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
        };
        business.Add(queue);
        await business.SaveChangesAsync();
        using var session = new CertificationPerformanceSession(campaignId, queue.PublicId);
        var report = session.Finish(run.PublicId, "Completada");
        await using var blocker = fixture.CreateContext();
        await blocker.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await blocker.Database.BeginTransactionAsync();
            var entity = blocker.Model.FindEntityType(typeof(CertificationCampaignEvent))!;
            var table = $"[{entity.GetSchema()!.Replace("]", "]]")}].[{entity.GetTableName()!.Replace("]", "]]")}]";
            var lockSql = $"SELECT TOP (1) [Id] FROM {table} WITH (TABLOCKX, HOLDLOCK)";
            await blocker.Database.ExecuteSqlRawAsync(lockSql);
            var elapsed = Stopwatch.StartNew();
            var write = CertificationPerformanceWriter.TryWriteAsync(business, run.CertificationCampaignId,
                run.Id, report, NullLogger.Instance);
            await using var runtime = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var progress = await new ExecutionQueueService(runtime).UpdateOwnedProgressByInternalIdAsync(
                queue.Id, "worker-medicion", TimeSpan.FromMinutes(10),
                new(99, 5, 5, "Diagnóstico bajo bloqueo controlado"), timeout.Token);
            Assert.NotNull(progress);
            Assert.False(await write.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(8), "El diagnóstico excedió el margen del presupuesto de tres segundos.");
            _output.WriteLine($"Escritura de diagnóstico bloqueada: {elapsed.Elapsed.TotalMilliseconds:F3} ms.");
            await transaction.RollbackAsync();
        });
        await using var verify = fixture.CreateContext();
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification,
            (await verify.CertificationCampaignRuns.SingleAsync(x => x.Id == run.Id)).Status);
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
        Assert.Equal(1, await verify.CertificationCampaignEvents.CountAsync(x =>
            x.CertificationCampaignRunId == run.Id && x.Stage == CertificationPerformanceWriter.EventStage));
        Assert.Equal(99, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id)).ProgressPercent);
    }

    private static async Task<CertificationPerformanceReport> ReadPerformanceAsync(SataxisDbContext db, long runId)
    {
        var entry = await db.CertificationCampaignEvents.AsNoTracking().SingleAsync(x =>
            x.CertificationCampaignRunId == runId && x.Stage == CertificationPerformanceWriter.EventStage);
        return JsonSerializer.Deserialize<CertificationPerformanceReport>(entry.DetailsJson)!;
    }

    private sealed class PerformanceLogger : ILogger<CertificationCampaignApplicationService>
    {
        internal List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
