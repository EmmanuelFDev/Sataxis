using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ScheduledConnectorReadTests
{
    [Fact]
    public void ScheduledJobRunHasRequiredNoActionForeignKeyAndHistoricalIndex()
    {
        using var db = CreateDbContext();
        var runType = db.Model.FindEntityType(typeof(ScheduledJobRun))!;
        var foreignKey = Assert.Single(runType.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ScheduledJob)
            && foreignKey.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(ScheduledJobRun.ScheduledJobId) }));

        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Contains(runType.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(ScheduledJobRun.ScheduledJobId) })
            && !index.IsUnique
            && string.IsNullOrWhiteSpace(index.GetFilter()));

        var jobType = db.Model.FindEntityType(typeof(ScheduledJob))!;
        Assert.Contains(jobType.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(ScheduledJob.Code) })
            && string.Equals(index.GetFilter(), "[IsDeleted] = 0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScheduledJobResponseIncludesSelectedConnectorPresentation()
    {
        await using var db = CreateDbContext();
        var connector = CreateConnector(1);
        connector.Name = "Conector seleccionado";
        var job = CreateConnectorReadJob(connector.PublicId);
        db.Connectors.Add(connector);
        db.ScheduledJobs.Add(job);
        await db.SaveChangesAsync();

        var service = new ScheduledJobService(db, new ExecutionQueueService(db));

        var response = await service.ToResponseAsync(job);

        Assert.Equal(connector.PublicId, response.ConnectorId);
        Assert.Equal("Conector seleccionado", response.ConnectorName);
    }

    [Fact]
    public async Task GovernedDeleteKeepsJobEffectiveUntilWorkerAndPreservesRunHistory()
    {
        await using var db = CreateDbContext();
        var job = CreateConnectorReadJob(Guid.NewGuid());
        job.LastResultMessage = "Resultado histórico conservado";
        db.ScheduledJobs.Add(job);
        await db.SaveChangesAsync();
        var run = new ScheduledJobRun
        {
            ScheduledJobId = job.Id,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
            FinishedAt = DateTimeOffset.UtcNow,
            Status = ExecutionQueueStatuses.Completed,
            ResultMessage = "Ejecución completada",
            DetailsJson = "{\"evidence\":true}"
        };
        db.ScheduledJobRuns.Add(run);
        await db.SaveChangesAsync();

        var queue = new ExecutionQueueService(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new ScheduledJobService(db, queue, tasks, PartialUpdateSqlFixture.Audit(db));

        var response = await service.DeleteAsync(job.PublicId);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var effective = await db.ScheduledJobs.IgnoreQueryFilters().SingleAsync(x => x.Id == job.Id);
        Assert.False(effective.IsDeleted);
        Assert.True(effective.IsEnabled);
        Assert.Equal("Idle", effective.Status);
        Assert.Equal("Resultado histórico conservado", effective.LastResultMessage);
        await service.DecorateDeletionStateAsync(new[] { effective });
        Assert.True(effective.DeletionPending);
        Assert.NotNull(effective.DeletionTaskId);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateMutationAsync(job.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.ScheduledJobEntityType);
        var pendingResponse = await service.ToResponseAsync(effective);
        var pendingOperation = Assert.Single(pendingResponse.GovernedOperations);
        Assert.Equal(task.PublicId, pendingOperation.TaskId);
        Assert.True(pendingOperation.IsPending);
        Assert.True(pendingResponse.DeletionPending);
        var queueItem = Assert.Single((await service.GetQueueOverviewAsync(false)).Items);
        Assert.Equal(task.PublicId, Assert.Single(queueItem.GovernedOperations!).TaskId);
        Assert.True(queueItem.DeletionPending);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteByInternalIdAsync(job.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        task.Status = ExecutionQueueStatuses.Completed;
        task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var deleted = await db.ScheduledJobs.IgnoreQueryFilters().SingleAsync(x => x.Id == job.Id);
        var preservedRun = await db.ScheduledJobRuns.IgnoreQueryFilters().SingleAsync(x => x.Id == run.Id);
        Assert.True(deleted.IsDeleted);
        Assert.True(deleted.IsEnabled);
        Assert.Equal("Idle", deleted.Status);
        Assert.Equal("Resultado histórico conservado", deleted.LastResultMessage);
        Assert.False(preservedRun.IsDeleted);
        Assert.Equal("Ejecución completada", preservedRun.ResultMessage);
        Assert.Equal("{\"evidence\":true}", preservedRun.DetailsJson);
        var terminalResponse = await service.ToResponseAsync(deleted);
        Assert.Empty(terminalResponse.GovernedOperations);
        Assert.False(terminalResponse.DeletionPending);
        Assert.Single((await service.GetRunsAsync(job.PublicId, 50))!.Items);
    }

    [Fact]
    public async Task DeleteIsBlockedWhileScheduledExecutionIsQueuedOrRunning()
    {
        await using var db = CreateDbContext();
        var queuedJob = CreateConnectorReadJob(Guid.NewGuid());
        var runningJob = CreateConnectorReadJob(Guid.NewGuid());
        db.ScheduledJobs.AddRange(queuedJob, runningJob);
        await db.SaveChangesAsync();
        db.ScheduledJobRuns.Add(new ScheduledJobRun
        {
            ScheduledJobId = runningJob.Id,
            Status = ExecutionQueueStatuses.Running,
            ResultMessage = "En ejecución",
            DetailsJson = "{}"
        });
        await db.SaveChangesAsync();

        var queue = new ExecutionQueueService(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new ScheduledJobService(db, queue, tasks);
        Assert.NotNull(await service.RunNowAsync(queuedJob.PublicId));

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(queuedJob.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteAsync(runningJob.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle)
            .ToListAsync());
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FrontendShowsPendingDeletionAndDoesNotExposeDeletedOrRestoreControls()
    {
        var root = FindRepositoryRoot();
        var table = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "components", "ScheduledJobsCatalog.tsx"));
        var queueTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "components", "ScheduledQueueCatalog.tsx"));
        var hook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "hooks", "useDeleteScheduledJob.ts"));
        var repository = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "api", "scheduledJobsRepository.ts"));
        var presentation = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "domain", "scheduledJobPresentation.tsx"));
        var scheduler = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "ScheduledExecutionCoordinator.cs"));

        Assert.Contains("Eliminación pendiente", presentation, StringComparison.Ordinal);
        Assert.Contains("Eliminar proceso programado", hook, StringComparison.Ordinal);
        Assert.Contains("deletionPendingOf", table + queueTable + hook, StringComparison.Ordinal);
        Assert.Contains("getAccessApprovalPolicy", hook, StringComparison.Ordinal);
        Assert.Contains("api.raw<DeleteExecutionResult>", repository, StringComparison.Ordinal);
        Assert.Contains("method: 'DELETE'", repository, StringComparison.Ordinal);
        Assert.Contains("useGovernedOperationToast", hook, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", hook, StringComparison.Ordinal);
        Assert.Contains("deleteMode === 'Immediate'", hook, StringComparison.Ordinal);
        Assert.Contains("OperationalCatalogLifecycle", scheduler, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", table + queueTable + hook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Restaurar", table + queueTable + hook, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunNowAsync_EnqueuesRealScheduledJob_WithoutFakeCompletedHistory()
    {
        await using var db = CreateDbContext();
        var connectorPublicId = Guid.NewGuid();
        var job = CreateConnectorReadJob(connectorPublicId);
        db.ScheduledJobs.Add(job);
        await db.SaveChangesAsync();

        var service = new ScheduledJobService(db, new ExecutionQueueService(db));

        var result = await service.RunNowAsync(job.PublicId);

        Assert.NotNull(result);
        Assert.Equal("Queued", result!.Status);
        Assert.Empty(await db.ScheduledJobRuns.ToListAsync());

        var queueItem = Assert.Single(await db.ExecutionQueueItems.ToListAsync())!;
        Assert.Equal("ScheduledJob", queueItem.JobType);
        Assert.Equal("Queued", queueItem.Status);
        Assert.Contains($"\"scheduledJobId\":{job.Id}", queueItem.PayloadJson ?? string.Empty);
    }

    [Fact]
    public async Task ExecuteAsync_ConnectorRead_RunsConnectorCaptureAndPersistsActualResult()
    {
        await using var db = CreateDbContext();
        var technicalConnection = new TechnicalConnection
        {
            PublicId = Guid.NewGuid(),
            Code = $"TECH-CONN-{Guid.NewGuid():N}",
            Name = "Conexión técnica de prueba",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = 1,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = CreateConnector(technicalConnection.Id);
        var job = CreateConnectorReadJob(connector.PublicId);
        db.Connectors.Add(connector);
        db.ScheduledJobs.Add(job);
        await db.SaveChangesAsync();

        var capture = new RecordingConnectorCaptureService();
        var processor = new ScheduledJobExecutionProcessor(db, null!, null!, capture);

        var request = CreateExecutionRequest(job) with { ExecutionQueueItemPublicId = Guid.NewGuid() };
        var result = await processor.ExecuteAsync(request);

        Assert.True(result.Success);
        Assert.Equal(connector.PublicId, capture.TestedConnectorId);
        Assert.Equal(connector.PublicId, capture.CapturedConnectorId);
        Assert.NotNull(capture.CaptureRequest);
        Assert.False(capture.CaptureRequest!.DryRun);
        Assert.Equal($"Programación:{job.Code}", capture.CaptureRequest.TriggeredBy);

        var persistedRun = Assert.Single(await db.ScheduledJobRuns.ToListAsync());
        Assert.Equal("Completed", persistedRun.Status);
        Assert.Contains("Sincronización real completada", persistedRun.ResultMessage);
        Assert.Contains(capture.RunId.ToString(), persistedRun.DetailsJson);
        using var details = JsonDocument.Parse(persistedRun.DetailsJson);
        Assert.Equal(request.ExecutionQueueItemPublicId, details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());

        var persistedJob = await db.ScheduledJobs.SingleAsync();
        Assert.Equal("Idle", persistedJob.Status);
        Assert.Contains("Sincronización real completada", persistedJob.LastResultMessage);
    }

    [Fact]
    public async Task ExecuteAsync_ConnectorRead_WithUnknownConnector_PersistsFailure()
    {
        await using var db = CreateDbContext();
        var job = CreateConnectorReadJob(Guid.NewGuid());
        db.ScheduledJobs.Add(job);
        await db.SaveChangesAsync();

        var processor = new ScheduledJobExecutionProcessor(
            db,
            null!,
            null!,
            new RecordingConnectorCaptureService());

        var request = CreateExecutionRequest(job) with { ExecutionQueueItemPublicId = Guid.NewGuid() };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => processor.ExecuteAsync(request));

        Assert.Contains("no existe", error.Message, StringComparison.OrdinalIgnoreCase);
        var persistedRun = Assert.Single(await db.ScheduledJobRuns.ToListAsync());
        Assert.Equal("Failed", persistedRun.Status);
        using var details = JsonDocument.Parse(persistedRun.DetailsJson);
        Assert.Equal(request.ExecutionQueueItemPublicId, details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
        var persistedJob = await db.ScheduledJobs.SingleAsync();
        Assert.Equal("Failed", persistedJob.Status);
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"scheduled-connector-read-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static Connector CreateConnector(long technicalConnectionId)
    {
        return new()
        {
            PublicId = Guid.NewGuid(),
            Code = $"CONN-{Guid.NewGuid():N}",
            Name = "Conector de prueba",
            TechnicalConnectionId = technicalConnectionId,
            Status = "Active"
        };
    }

    private static ScheduledJob CreateConnectorReadJob(Guid connectorPublicId)
    {
        return new()
        {
            PublicId = Guid.NewGuid(),
            Code = $"SYNC-{Guid.NewGuid():N}",
            RowVersion = new byte[8],
            Name = "Sincronización programada de prueba",
            JobType = "ConnectorRead",
            ScheduleType = "Manual",
            CronExpression = "",
            ParametersJson = $"{{\"connectorId\":\"{connectorPublicId}\",\"dryRun\":false}}",
            IsEnabled = true,
            Status = "Idle"
        };
    }

    private static ScheduledJobExecutionRequest CreateExecutionRequest(ScheduledJob job)
    {
        return new(
            job.Id,
            job.Code,
            "",
            job.ParametersJson,
            false,
            "",
            "",
            0,
            "{}");
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-procesos-programados";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "scheduled-job-lifecycle-test";
        public string RequestPath => "/tests/scheduled-job-lifecycle";
        public string HttpMethod => "DELETE";
    }

    private sealed class RecordingConnectorCaptureService : IConnectorCaptureService
    {
        public Guid RunId { get; } = Guid.NewGuid();
        public Guid? TestedConnectorId { get; private set; }
        public Guid? CapturedConnectorId { get; private set; }
        public RunConnectorRequest? CaptureRequest { get; private set; }

        public Task<ConnectorTestResultDto> TestAsync(
            Guid connectorId,
            CancellationToken cancellationToken = default
        )
        {
            TestedConnectorId = connectorId;
            return Task.FromResult(new ConnectorTestResultDto(
                true,
                "Conexión verificada.",
                new Dictionary<string, object?>()));
        }

        public Task<ConnectorPreviewResultDto> PreviewAsync(
            Guid connectorId,
            int limit = 20,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<ConnectorRunSummaryDto?> CaptureAsync(
            Guid connectorId,
            RunConnectorRequest request,
            CancellationToken cancellationToken = default
        )
        {
            CapturedConnectorId = connectorId;
            CaptureRequest = request;
            return Task.FromResult<ConnectorRunSummaryDto?>(new ConnectorRunSummaryDto(
                RunId,
                "CONN-RUN-TEST",
                "Completed",
                7,
                7,
                0,
                0,
                "Sincronización real completada."));
        }

        public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
            CertificationScope scope,
            CancellationToken cancellationToken = default,
            bool populationResolved = false,
            Func<int, int, CancellationToken, Task>? progressCallback = null
        )
        {
            throw new NotSupportedException();
        }

        public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
            CertificationScope scope,
            IReadOnlySet<Guid> connectorIds,
            CancellationToken cancellationToken = default,
            bool populationResolved = false,
            Func<int, int, CancellationToken, Task>? progressCallback = null
        )
        {
            throw new NotSupportedException();
        }
    }
}
