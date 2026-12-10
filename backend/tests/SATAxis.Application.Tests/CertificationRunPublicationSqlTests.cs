using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Connectors;
using SATAxis.Application.Configuration;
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
    public async Task RunCannotBeVerifiedWhileItsPackageIsBeingCreated()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring: false, count: 1));
        var barrier = new PackageSaveBarrier();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(barrier).Options;
        await using var executorDb = new SataxisDbContext(options);
        var progress = new List<CertificationCampaignExecutionProgress>();
        var execution = CreateService(executorDb, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL",
            progressCallback: (update, _) => { progress.Add(update); return Task.CompletedTask; });
        try
        {
            await barrier.WaitAsync();
            await using var observer = fixture.CreateContext();
            var run = await observer.CertificationCampaignRuns.AsNoTracking()
                .SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
            Assert.Equal(CertificationCampaignRunStatuses.Running, run.Status);
            Assert.All(progress, update => Assert.True(update.Percent < CertificationCampaignProgressPolicy.EvidenceSealed));
            var user = await observer.SysUsers.AsNoTracking().SingleAsync(x => x.PersonId == run.OwnerPersonIdSnapshot);
            var workbench = new CertificationWorkbenchApplicationService(
                new EfApplicationDataSession(observer), null!, null!, null!,
                new EffectiveAccessCalculationService(observer), new Verifier(user.PublicId),
                PartialUpdateSqlFixture.Audit(observer));
            var payload = JsonSerializer.SerializeToElement(new
            {
                comment = "Verificación concurrente",
                rowVersion = Convert.ToBase64String(run.RowVersion)
            });
            var response = await workbench.VerifyRunAsync(run.PublicId, payload, CancellationToken.None);
            Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        }
        finally
        {
            barrier.Release();
        }
        await execution;
        await using var verify = fixture.CreateContext();
        var completed = await verify.CertificationCampaignRuns.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, completed.Status);
        Assert.Null(completed.VerifiedAt);
        var notices194 = await verify.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.ResourceId == completed.PublicId).ToArrayAsync();
        Assert.Equal(2, notices194.Length);
        Assert.Single(notices194, x => x.Kind == "ProcessStarted");
        Assert.Single(notices194, x => x.Kind == "ProcessResult");
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == completed.Id)).Status);
        Assert.Equal(99, progress.Last().Percent);
        Assert.Equal(5, progress.Last().Current);
        Assert.Equal(5, progress.Last().Total);
        Assert.Contains(progress, update => update.Percent == 90);
        Assert.Contains(progress, update => update.Percent == 97);
        Assert.All(progress.Zip(progress.Skip(1)), pair => Assert.True(pair.Second.Percent >= pair.First.Percent));
        Assert.DoesNotContain(progress, update => update.Percent == 100);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublishedResultKeepsItsQueueProgressDuringFinalizationAndAfterFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring: false, count: 1));
        var job = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Certification, JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Running, ProgressPercent = 98, ProgressCurrent = 4, ProgressTotal = 5,
            ProgressMessage = "Resultado auditado", CorrelationId = Guid.NewGuid().ToString("N")
        };
        await using (var seed = fixture.CreateContext())
        {
            seed.ExecutionQueueItems.Add(job);
            await seed.SaveChangesAsync();
        }
        await using var db = fixture.CreateContext();
        var audit = new CallbackAuditWriter(async () =>
        {
            await using var observer = fixture.CreateContext();
            var summary = Assert.Single((await CreateService(observer, new EmptyCapture()).ListRunsAsync()).Items);
            Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, summary.Status);
            Assert.Equal(job.PublicId, summary.ExecutionQueueItemId);
            Assert.NotNull(summary.Progress);
            Assert.False(summary.Progress.IsTerminal);
            Assert.Equal(98, summary.Progress.ProgressPercent);
        });
        await CreateService(db, new EmptyCapture(), audit).ExecuteAsync(campaignId, "Prueba SQL",
            executionQueueItemPublicId: job.PublicId);
        await using var verify = fixture.CreateContext();
        var storedJob = await verify.ExecutionQueueItems.SingleAsync(x => x.PublicId == job.PublicId);
        storedJob.Status = ExecutionQueueStatuses.Failed;
        storedJob.ProgressPercent = 98;
        await verify.SaveChangesAsync();
        var failed = Assert.Single((await CreateService(verify, new EmptyCapture()).ListRunsAsync()).Items);
        Assert.NotNull(failed.Progress);
        Assert.True(failed.Progress.IsTerminal);
        Assert.Equal(98, failed.Progress.ProgressPercent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SealedRunsCanBeVerifiedWithoutChangingIncompleteEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignIds = await SeedCampaignsAsync(fixture, recurring: false, count: 2);
        for (var index = 0; index < campaignIds.Length; index++)
        {
            var campaignId = campaignIds[index];
            await using (var executionDb = fixture.CreateContext())
                await CreateService(executionDb, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL");

            await using var db = fixture.CreateContext();
            var run = await db.CertificationCampaignRuns.SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
            var user = await db.SysUsers.AsNoTracking().SingleAsync(x => x.PersonId == run.OwnerPersonIdSnapshot);
            if (index == 1)
            {
                run.EvidenceStatus = CertificationEvidenceStatuses.Partial;
                run.AvailableEvidenceSourceCount = 1;
                run.UnavailableEvidenceSourceCount = 1;
                await db.SaveChangesAsync();
            }
            var evidenceStatus = run.EvidenceStatus;
            var unavailableSources = run.UnavailableEvidenceSourceCount;
            Assert.Equal("Sealed", (await db.CertificationEvidencePackages.AsNoTracking()
                .SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
            var ownerService = new CertificationCampaignApplicationService(
                db, new CertificationEvaluationEngine(), PartialUpdateSqlFixture.Audit(db),
                new EmptyCapture(), null!, new Verifier(user.PublicId));
            Assert.True((await ownerService.GetRunAsync(run.PublicId))?.Run.CanVerify == true);

            var workbench = new CertificationWorkbenchApplicationService(
                new EfApplicationDataSession(db), null!, null!, null!,
                new EffectiveAccessCalculationService(db), new Verifier(user.PublicId),
                PartialUpdateSqlFixture.Audit(db));
            var payload = JsonSerializer.SerializeToElement(new
            {
                comment = "Verificación de cobertura incompleta",
                rowVersion = Convert.ToBase64String(run.RowVersion)
            });
            var response = await workbench.VerifyRunAsync(run.PublicId, payload, CancellationToken.None);
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);

            await using var persistedDb = fixture.CreateContext();
            var persisted = await persistedDb.CertificationCampaignRuns.AsNoTracking()
                .SingleAsync(x => x.PublicId == run.PublicId);
            Assert.Equal(CertificationCampaignRunStatuses.Verified, persisted.Status);
            Assert.Equal(evidenceStatus, persisted.EvidenceStatus);
            Assert.Equal(unavailableSources, persisted.UnavailableEvidenceSourceCount);
            Assert.Equal("Verificación de cobertura incompleta", persisted.VerificationComment);
            Assert.NotNull(persisted.VerifiedAt);
            Assert.True(await persistedDb.CertificationCampaignEvents.AsNoTracking()
                .AnyAsync(x => x.CertificationCampaignRunId == persisted.Id && x.Stage == "RunVerified"));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LateExecutorFailureCannotReplaceAConfirmedVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring: false, count: 1));
        await using var executorDb = fixture.CreateContext();
        var audit = new CallbackAuditWriter(async () =>
        {
            await using var observer = fixture.CreateContext();
            var run = await observer.CertificationCampaignRuns.AsNoTracking()
                .SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
            var user = await observer.SysUsers.AsNoTracking().SingleAsync(x => x.PersonId == run.OwnerPersonIdSnapshot);
            var workbench = new CertificationWorkbenchApplicationService(
                new EfApplicationDataSession(observer), null!, null!, null!,
                new EffectiveAccessCalculationService(observer), new Verifier(user.PublicId),
                PartialUpdateSqlFixture.Audit(observer));
            var payload = JsonSerializer.SerializeToElement(new
            {
                comment = "Verificación confirmada antes de un fallo tardío",
                rowVersion = Convert.ToBase64String(run.RowVersion)
            });
            Assert.Equal(UseCaseHttpStatus.Ok,
                (await workbench.VerifyRunAsync(run.PublicId, payload, CancellationToken.None)).Status);
            throw new InvalidOperationException("Fallo tardío inyectado en auditoría.");
        });
        var service = CreateService(executorDb, new EmptyCapture(completeEvidence: true), audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(campaignId, "Prueba SQL"));

        await using var verify = fixture.CreateContext();
        var storedRun = await verify.CertificationCampaignRuns.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
        Assert.Equal(CertificationCampaignRunStatuses.Verified, storedRun.Status);
        Assert.NotNull(storedRun.VerifiedAt);
        Assert.False(await verify.CertificationCampaignEvents.AsNoTracking()
            .AnyAsync(x => x.CertificationCampaignRunId == storedRun.Id && x.Stage == "EvaluationFailed"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PackageFailureRollsBackEvaluationAndLeavesRunFailed()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring: false, count: 1));
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new PackageFailureInterceptor()).Options;
        await using var db = new SataxisDbContext(options);
        var queueItemId = Guid.NewGuid();
        var progress = new List<CertificationCampaignExecutionProgress>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(db, new EmptyCapture()).ExecuteAsync(campaignId, "Prueba SQL", CancellationToken.None, queueItemId,
                (update, _) => { progress.Add(update); return Task.CompletedTask; }));
        Assert.Equal(93, progress.Last().Percent);
        Assert.DoesNotContain(progress, update => update.Percent >= 96);

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaign!.PublicId == campaignId);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, run.Status);
        var startedEvent = await verify.CertificationCampaignEvents.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == run.Id && x.Stage == "EvaluationStarted");
        using (var details = JsonDocument.Parse(startedEvent.DetailsJson))
        {
            Assert.Equal(queueItemId, details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
        }
        var detail = await CreateService(verify, new EmptyCapture()).GetRunAsync(run.PublicId);
        Assert.Equal(queueItemId, detail?.Run.ExecutionQueueItemId);

        var legacyEvent = await verify.CertificationCampaignEvents
            .SingleAsync(x => x.Id == startedEvent.Id);
        legacyEvent.DetailsJson = "{}";
        var legacyQueueItem = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Certification,
            JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Failed,
            EntityType = nameof(CertificationCampaign),
            EntityId = run.CertificationCampaignId,
            CorrelationId = Guid.NewGuid().ToString("N"),
            StartedAt = run.StartedAt.AddSeconds(-1),
            FinishedAt = run.FinishedAt!.Value.AddSeconds(1)
        };
        verify.ExecutionQueueItems.Add(legacyQueueItem);
        await verify.SaveChangesAsync();
        verify.ChangeTracker.Clear();

        var legacyDetail = await CreateService(verify, new EmptyCapture()).GetRunAsync(run.PublicId);
        Assert.Equal(legacyQueueItem.PublicId, legacyDetail?.Run.ExecutionQueueItemId);

        verify.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Certification,
            JobType = CertificationCampaignQueueJobTypes.Execute,
            Status = ExecutionQueueStatuses.Failed,
            EntityType = nameof(CertificationCampaign),
            EntityId = run.CertificationCampaignId,
            CorrelationId = Guid.NewGuid().ToString("N"),
            StartedAt = run.StartedAt.AddSeconds(-2),
            FinishedAt = run.FinishedAt.Value.AddSeconds(2)
        });
        await verify.SaveChangesAsync();
        verify.ChangeTracker.Clear();
        Assert.Null((await CreateService(verify, new EmptyCapture()).GetRunAsync(run.PublicId))?.Run.ExecutionQueueItemId);
        Assert.Empty(await verify.CertificationEvidencePackages.AsNoTracking().ToArrayAsync());
        Assert.Empty(await verify.CertificationItems.AsNoTracking().ToArrayAsync());
        Assert.True(await verify.CertificationCampaignEvents.AsNoTracking()
            .AnyAsync(x => x.CertificationCampaignRunId == run.Id && x.Stage == "EvaluationFailed"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ParallelCampaignsPublishDistinctSealedAutomaticPackages()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaigns = await SeedCampaignsAsync(fixture, recurring: false);

        async Task Execute(Guid campaignId)
        {
            await using var db = fixture.CreateContext();
            var service = CreateService(db, new EmptyCapture());
            await service.ExecuteAsync(campaignId, "Prueba SQL");
        }
        await Task.WhenAll(campaigns.Select(Execute));

        await using var verify = fixture.CreateContext();
        var runs = await verify.CertificationCampaignRuns.AsNoTracking().ToArrayAsync();
        var packages = await verify.CertificationEvidencePackages.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, runs.Length);
        Assert.All(runs, run => Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status));
        Assert.Equal(2, packages.Length);
        Assert.Equal(2, packages.Select(x => x.PackageNumber).Distinct().Count());
        Assert.All(packages, package => Assert.Equal("Sealed", package.Status));
        foreach (var run in runs)
        {
            var package = Assert.Single(packages.Where(x => x.CertificationCampaignRunId == run.Id));
            var itemReferences = await verify.CertificationItems.AsNoTracking()
                .Where(x => x.CertificationCampaignRunId == run.Id)
                .Select(x => x.EvidencePackageItemReference).ToArrayAsync();
            Assert.Equal(run.TotalItems, itemReferences.Length);
            Assert.All(itemReferences, reference => Assert.StartsWith($"evidence-package:{package.PublicId}/item:", reference));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PauseDuringCaptureDoesNotFailTheRunningOccurrence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = Assert.Single(await SeedCampaignsAsync(fixture, recurring: true));
        var scheduledAt = DateTimeOffset.UtcNow;
        await using var db = fixture.CreateContext();
        var capture = new EmptyCapture(async () =>
        {
            await using var other = fixture.CreateContext();
            var campaign = await other.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
            campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Paused;
            campaign.Status = CertificationCampaignStatuses.Paused;
            await other.SaveChangesAsync();
        });
        await CreateService(db, capture).ExecuteRecurringAsync(campaignId, scheduledAt, 1, "Prueba SQL");

        await using var verify = fixture.CreateContext();
        var storedCampaign = await verify.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == campaignId);
        var run = await verify.CertificationCampaignRuns.AsNoTracking().SingleAsync(x => x.CertificationCampaignId == storedCampaign.Id);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Paused, storedCampaign.RecurrenceStatus);
        Assert.Equal(CertificationCampaignStatuses.Paused, storedCampaign.Status);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
    }

    private static CertificationCampaignApplicationService CreateService(
        SATAxis.Infrastructure.Data.SataxisDbContext db, IConnectorCaptureService capture,
        IAuditWriter? audit = null)
    {
        return new CertificationCampaignApplicationService(
            db, new CertificationEvaluationEngine(), audit ?? PartialUpdateSqlFixture.Audit(db),
            capture, null!, PartialUpdateSqlFixture.CurrentUser());
    }

    private static async Task<Guid[]> SeedCampaignsAsync(PartialUpdateSqlFixture fixture, bool recurring, int? count = null)
    {
        await using var db = fixture.CreateContext();
        db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var owner = new Person
        {
            EmployeeNumber = "PUBLICATION-OWNER", FirstName = "Ana", LastName = "Prueba",
            Email = "certification@example.invalid", EmploymentStatus = "Active"
        };
        db.Add(owner);
        await db.SaveChangesAsync();
        db.Add(new SysUser
        {
            Username = "publication-owner", DisplayName = "Ana Prueba", Email = owner.Email,
            PersonId = owner.Id, IsActive = true
        });
        await db.SaveChangesAsync();
        var campaigns = Enumerable.Range(1, count ?? (recurring ? 1 : 2)).Select(index => new CertificationCampaign
        {
            Code = $"PUBLICATION-{index}", Name = $"Campaña {index}", OwnerPersonId = owner.Id,
            ScopeJson = "{}", Status = CertificationCampaignStatuses.Scheduled,
            RecurrenceStatus = recurring ? CertificationCampaignRecurrenceStatuses.Active : string.Empty,
            RecurrenceRevision = recurring ? 1 : 0,
            NextOccurrenceAt = recurring ? DateTimeOffset.UtcNow.AddDays(1) : null,
            Schedule = recurring ? "0 0 * * *" : string.Empty
        }).ToArray();
        db.AddRange(campaigns);
        await db.SaveChangesAsync();
        return campaigns.Select(x => x.PublicId).ToArray();
    }

    private sealed class EmptyCapture(Func<Task>? before = null, bool completeEvidence = false) : IConnectorCaptureService
    {
        public Task<ConnectorTestResultDto> TestAsync(Guid connectorId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConnectorPreviewResultDto> PreviewAsync(Guid connectorId, int limit = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConnectorRunSummaryDto?> CaptureAsync(Guid connectorId, RunConnectorRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
            CertificationScope scope, CancellationToken cancellationToken = default, bool populationResolved = false,
            Func<int, int, CancellationToken, Task>? progressCallback = null)
        {
            if (before is not null) await before();
            var sources = completeEvidence
                ? new[] { new CertificationEvidenceSourceResult(Guid.NewGuid(), "PUBLICATION", "Fuente de prueba",
                    TechnicalConnectionTypes.SqlServer, ConnectorRunStatuses.Completed, Guid.NewGuid(),
                    1, 1, 0, 0, DateTimeOffset.UtcNow, "Captura completa de prueba.",
                    AbsenceEvidenceComplete: true) }
                : [];
            return new CertificationEvidencePreparationResult(true, DateTimeOffset.UtcNow, sources, [], []);
        }
        public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
            CertificationScope scope, IReadOnlySet<Guid> connectorIds, CancellationToken cancellationToken = default,
            bool populationResolved = false, Func<int, int, CancellationToken, Task>? progressCallback = null)
            => PrepareCertificationEvidenceAsync(scope, cancellationToken, populationResolved, progressCallback);
    }

    private sealed class PackageSaveBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _seen;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<CertificationEvidencePackage>()
                    .Any(x => x.State == EntityState.Added) == true
                && Interlocked.Exchange(ref _seen, 1) == 0)
            {
                _entered.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }

        public Task WaitAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        public void Release() => _release.TrySetResult();
    }

    private sealed class PackageFailureInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<CertificationEvidencePackage>()
                    .Any(x => x.State == EntityState.Added) == true)
                throw new InvalidOperationException("Fallo inyectado antes de guardar el paquete.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Verifier(Guid publicId) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => publicId;
        public string Username => "publication-owner";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "publication-verification";
        public string RequestPath => "/api/certification";
        public string HttpMethod => "POST";
    }

    private sealed class CallbackAuditWriter(Func<Task> afterPublication) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success",
            string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null,
            string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null)
        {
            return action == "CertificationCampaignExecuted" ? afterPublication() : Task.CompletedTask;
        }
    }
}
