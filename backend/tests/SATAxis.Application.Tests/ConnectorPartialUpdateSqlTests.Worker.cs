using Microsoft.EntityFrameworkCore;
using System.Net;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    private static async Task ApplyTechnicalModelThroughWorkerAsync(
        SataxisDbContext db,
        bool connector,
        long taskId,
        ITechnicalConnectionConsoleApplicationService? connectionModel = null)
    {
        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == taskId);
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(taskId)
            ?? throw new InvalidOperationException("No se encontró la tarea de configuración técnica de prueba.");
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!,
            connectorModels: connector ? GovernedConnectors(db) : null,
            connectorOperations: connector ? new ConnectorOperationConfigurationService(db, PartialUpdateSqlFixture.Audit(db)) : null,
            connectionModels: connector ? null : connectionModel ?? GovernedConnections(db));

        Assert.True(handler.CanHandle(item.JobType));
        await handler.HandleAsync(new(item, QueuePayload.Parse(task.PayloadJson), new TechnicalModelRuntime()), default);
    }

    private const string ContractUsername = "operador-contratos-conector";

    private static AccessChangeTaskApplicationService ContractTasks(SataxisDbContext db, IAuditWriter audit)
    {
        var user = db.SysUsers.AsNoTracking().SingleOrDefault(x => x.Username == ContractUsername);
        return new(db, user is null ? PartialUpdateSqlFixture.CurrentUser() : new LocalModelChangeTestActor(user).ForSubmission(), audit: audit);
    }

    private static ConnectorOperationConfigurationService ContractOperations(SataxisDbContext db, IAuditWriter? audit = null)
    {
        var proposalAudit = PartialUpdateSqlFixture.Audit(db);
        return new(db, audit ?? proposalAudit, ContractTasks(db, proposalAudit));
    }

    private static async Task<HttpStatusCode> SendAndApplyTechnicalConfigurationAsync(PartialUpdateSqlFixture fixture, HttpMethod method, string route, string json)
    {
        var status = await fixture.SendAsync(method, route, json);
        if ((int)status < 300)
        {
            await using var db = fixture.CreateContext();
            await FinishTechnicalConfigurationAsync(db);
        }
        return status;
    }

    private static async Task FinishTechnicalConfigurationAsync(SataxisDbContext db,
        ITechnicalConnectionConsoleApplicationService? connectionModel = null)
    {
        var next = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle
            && (x.EntityType == nameof(Connector) || x.EntityType == nameof(TechnicalConnection))
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Queued));
        if (next is null) return;
        // Estas pruebas completan el trabajo exacto que devolvió el guardado. La política de despacho tiene pruebas propias.
        Assert.False(await db.ApprovalWorkflows.AnyAsync(row => row.SourceId == next.PublicId && row.Status == "Pending"));
        next.Status = ExecutionQueueStatuses.Running;
        next.StartedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        await ApplyTechnicalModelThroughWorkerAsync(db, next.EntityType == nameof(Connector), next.Id, connectionModel);
        db.ChangeTracker.Clear();
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(next.Id, new(true));
    }

    private static async Task AssertCompletedConfigurationJobsAsync(SataxisDbContext db, int count, int cancelledJobs = 0)
    {
        var all = await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync();
        Assert.Equal(cancelledJobs, all.Count(job => job.Status == ExecutionQueueStatuses.Cancelled));
        var jobs = all.Where(job => job.Status != ExecutionQueueStatuses.Cancelled).ToArray();
        Assert.Equal(count, jobs.Length);
        Assert.All(jobs, job =>
        {
            Assert.Equal(ExecutionQueueTypes.TechnicalCatalogLifecycle, job.JobType);
            Assert.Equal(ExecutionQueueStatuses.Completed, job.Status);
        });
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking().ToArrayAsync();
        Assert.Equal(jobs.Select(job => job.Id).Order(), snapshots.Select(snapshot => snapshot.ExecutionQueueItemId).Order());
        Assert.All(snapshots, snapshot => Assert.NotNull(snapshot.AppliedAt));
    }

    private static bool IsTechnicalConfigurationApplicationAudit(AuditLog entry)
        => entry.Action is "Create" or "Update" or "UpdateAttributes" or "UpdateConnectorOperationConfiguration";

    private sealed class TechnicalModelRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
