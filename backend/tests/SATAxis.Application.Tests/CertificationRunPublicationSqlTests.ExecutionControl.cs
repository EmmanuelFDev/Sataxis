using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationRunPublicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetryingFailedWorkCreatesANewRunAndPreservesTheFailedAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        var captures = 0;
        var capture = new EmptyCapture(() => { captures++; return Task.CompletedTask; }, completeEvidence: true);
        await using (var first = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(first, capture).ExecuteAsync(
                campaignId, "Primer intento", executionQueueItemPublicId: job.PublicId,
                progressCallback: (progress, _) => progress.IsSafeCheckpoint && captures > 0
                    ? Task.FromException(new InvalidOperationException("Falló la evaluación después de capturar evidencia."))
                    : Task.CompletedTask));

        await using (var retry = fixture.CreateContext())
            await CreateService(retry, capture).ExecuteAsync(campaignId, "Reintento del trabajo", executionQueueItemPublicId: job.PublicId);

        await using var observer = fixture.CreateContext();
        var runs = await observer.CertificationCampaignRuns.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(2, runs.Count);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, runs[0].Status);
        Assert.NotNull(runs[0].FinishedAt);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, runs[1].Status);
        Assert.NotEqual(runs[0].RunNumber, runs[1].RunNumber);
        Assert.Equal(2, captures);
        Assert.Equal(0, await observer.CertificationCampaignEvents.CountAsync(x => x.Stage == "EvaluationResumed"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExecutionControlPauseResumesTheSameRunAndCapturedEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        var captures = 0;
        var capture = new EmptyCapture(() => { captures++; return Task.CompletedTask; }, completeEvidence: true);
        await PauseExecutionAfterEvidenceAsync(fixture, campaignId, job, capture);
        await using var before = fixture.CreateContext();
        var paused = await before.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        Assert.Equal(CertificationCampaignRunStatuses.Paused, paused.Status);
        Assert.Null(paused.FinishedAt);
        Assert.Single(JsonSerializer.Deserialize<CertificationEvidenceSourceResult[]>(paused.EvidenceSourcesJson)!);
        var snapshot = paused.ScopeSnapshotJson;

        await using (var control = fixture.CreateContext())
        {
            var campaign = await control.CertificationCampaigns.SingleAsync();
            var response = await CreateControlWorkbench(control).ResumeRunAsync(paused.PublicId,
                new CertificationRunControlRequest(Convert.ToBase64String(campaign.RowVersion), "Continuar la ejecución de prueba."));
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        }
        await using (var resumed = fixture.CreateContext())
            await CreateService(resumed, capture).ExecuteAsync(campaignId, "Prueba de reanudación",
                executionQueueItemPublicId: job.PublicId);

        await using var observer = fixture.CreateContext();
        var completed = await observer.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        Assert.Equal(paused.Id, completed.Id);
        Assert.Equal(paused.RunNumber, completed.RunNumber);
        Assert.Equal(snapshot, completed.ScopeSnapshotJson);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, completed.Status);
        Assert.Equal(1, captures);
        Assert.Single(JsonSerializer.Deserialize<CertificationEvidenceSourceResult[]>(completed.EvidenceSourcesJson)!);
        Assert.Equal(1, await observer.CertificationCampaignEvents.CountAsync(x => x.Stage == "EvidenceCaptured"));
        Assert.Equal(1, await observer.CertificationCampaignEvents.CountAsync(x => x.Stage == "EvaluationResumed"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExecutionControlCancelsAPausedRunWithoutRemovingItsEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        await PauseExecutionAfterEvidenceAsync(fixture, campaignId, job, new EmptyCapture(completeEvidence: true));
        await using (var control = fixture.CreateContext())
        {
            var campaign = await control.CertificationCampaigns.SingleAsync();
            var activeRun = await control.CertificationCampaignRuns.SingleAsync();
            var response = await CreateControlWorkbench(control).CancelRunAsync(activeRun.PublicId,
                new CertificationRunControlRequest(Convert.ToBase64String(campaign.RowVersion), "Se canceló la ejecución pausada de prueba."));
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await control.ExecutionQueueItems.SingleAsync()).Status);
        }
        await using var observer = fixture.CreateContext();
        var run = await observer.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        Assert.Equal(CertificationCampaignRunStatuses.Cancelled, run.Status);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(CertificationCampaignStatuses.Cancelled, (await observer.CertificationCampaigns.SingleAsync()).Status);
        Assert.Single(JsonSerializer.Deserialize<CertificationEvidenceSourceResult[]>(run.EvidenceSourcesJson)!);
        Assert.Equal(1, await observer.CertificationCampaignEvents.CountAsync(x => x.Stage == "EvaluationCancelled"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(observer, new EmptyCapture()).ExecuteAsync(campaignId, "Reanudación inválida",
                executionQueueItemPublicId: job.PublicId));
        Assert.Equal(1, await observer.CertificationCampaignRuns.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExecutionControlLateCancellationPreservesTheConfirmedResult()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        var requested = false;
        await using (var executor = fixture.CreateContext())
            await CreateService(executor, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba de cierre",
                executionQueueItemPublicId: job.PublicId,
                progressCallback: async (update, _) =>
                {
                    if (!update.IsResultCommitted || requested) return;
                    requested = true;
                    await using var control = fixture.CreateContext();
                    await new ExecutionQueueService(control, PartialUpdateSqlFixture.CurrentUser())
                        .CancelByInternalIdAsync(job.Id, "Cancelación posterior al resultado confirmado.");
                    throw new CertificationExecutionControlRequestedException("Cancelación solicitada.", true);
                });
        Assert.True(requested);
        await using (var control = fixture.CreateContext())
        {
            var completed = await new ExecutionQueueService(control).CompleteByInternalIdAsync(job.Id,
                new CompleteExecutionQueueItemRequest(false, ErrorMessage: "Cancelación solicitada.",
                    ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
        await using var observer = fixture.CreateContext();
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification,
            (await observer.CertificationCampaignRuns.SingleAsync()).Status);
        Assert.False(await observer.CertificationCampaignEvents.AnyAsync(x => x.Stage == "EvaluationCancelled"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExecutionControlWorkerInterruptionKeepsTheSameRunResumable()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        await using (var executor = fixture.CreateContext())
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                CreateService(executor, new EmptyCapture()).ExecuteAsync(campaignId, "Interrupción del Worker",
                    executionQueueItemPublicId: job.PublicId,
                    progressCallback: (update, _) => update.IsSafeCheckpoint
                        ? Task.FromException(new OperationCanceledException("Se detuvo el Worker de prueba."))
                        : Task.CompletedTask));
        await using (var observer = fixture.CreateContext())
        {
            Assert.Equal(CertificationCampaignRunStatuses.Running,
                (await observer.CertificationCampaignRuns.SingleAsync()).Status);
            Assert.False(await observer.CertificationCampaignEvents.AnyAsync(x => x.Stage == "EvaluationFailed"));
        }
        await using (var executor = fixture.CreateContext())
            await CreateService(executor, new EmptyCapture()).ExecuteAsync(campaignId, "Recuperación del Worker",
                executionQueueItemPublicId: job.PublicId);
        await using var completed = fixture.CreateContext();
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification,
            (await completed.CertificationCampaignRuns.SingleAsync()).Status);
    }

    private static async Task<(long Id, Guid PublicId)> SeedExecutionControlJobAsync(PartialUpdateSqlFixture fixture, Guid campaignId)
    {
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
        var job = new ExecutionQueueItem
        {
            JobType = CertificationCampaignQueueJobTypes.Execute,
            EntityType = nameof(CertificationCampaign), EntityId = campaign.Id,
            Status = ExecutionQueueStatuses.Running, Attempts = 1,
            StartedAt = DateTimeOffset.UtcNow, AvailableAt = DateTimeOffset.UtcNow,
            LockedByWorkerName = "prueba-control", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5)
        };
        db.Add(job);
        await db.SaveChangesAsync();
        return (job.Id, job.PublicId);
    }

    private static async Task PauseExecutionAfterEvidenceAsync(PartialUpdateSqlFixture fixture, Guid campaignId,
        (long Id, Guid PublicId) job, IConnectorCaptureService capture)
    {
        var checkpoints = 0;
        await using (var executor = fixture.CreateContext())
            await Assert.ThrowsAsync<CertificationExecutionControlRequestedException>(() =>
                CreateService(executor, capture).ExecuteAsync(campaignId, "Prueba de pausa",
                    executionQueueItemPublicId: job.PublicId,
                    progressCallback: async (update, _) =>
                    {
                        if (!update.IsSafeCheckpoint || ++checkpoints != 3) return;
                        await using var control = fixture.CreateContext();
                        var campaign = await control.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
                        var run = await control.CertificationCampaignRuns.SingleAsync(x => x.CertificationCampaignId == campaign.Id);
                        var response = await CreateControlWorkbench(control).PauseRunAsync(run.PublicId,
                            new CertificationRunControlRequest(Convert.ToBase64String(campaign.RowVersion), "Pausa de prueba después de capturar evidencia."));
                        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
                        throw new CertificationExecutionControlRequestedException("Pausa solicitada.", false);
                    }));
        await using var completion = fixture.CreateContext();
        var paused = await new ExecutionQueueService(completion).CompleteOwnedByInternalIdAsync(job.Id, "prueba-control",
            new CompleteExecutionQueueItemRequest(false, ErrorMessage: "Pausa solicitada.", ErrorCode: "EXECUTION_CONTROL_REQUESTED")
                { ExpectedAttempt = 1 });
        Assert.Equal(ExecutionQueueStatuses.Paused, paused!.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExecutionControlRejectsAnOldCampaignVersionWithoutResumingTheJob()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, false, 1));
        var job = await SeedExecutionControlJobAsync(fixture, campaignId);
        await PauseExecutionAfterEvidenceAsync(fixture, campaignId, job, new EmptyCapture());
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var version = Convert.ToBase64String(campaign.RowVersion);
        campaign.Name = "Nombre modificado mientras el diálogo estaba abierto";
        await db.SaveChangesAsync();
        var run = await db.CertificationCampaignRuns.SingleAsync();
        var response = await CreateControlWorkbench(db).ResumeRunAsync(run.PublicId,
            new CertificationRunControlRequest(version, "Intento con una versión anterior."));
        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Equal(CertificationCampaignRunStatuses.Paused, run.Status);
    }

    private static CertificationWorkbenchApplicationService CreateControlWorkbench(SataxisDbContext db)
        => new(new EfApplicationDataSession(db), null!, new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser()),
            null!, null!, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));
}
