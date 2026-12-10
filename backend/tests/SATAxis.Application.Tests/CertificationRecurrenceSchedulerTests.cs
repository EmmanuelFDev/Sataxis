using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationRecurrenceSchedulerTests
{
    [Fact]
    public async Task SchedulerCoalescesDowntimeAndEnqueuesEachOccurrenceOnlyOnce()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-REC-SCHEDULER",
            Name = "Certificación recurrente",
            Description = "Prueba del planificador recurrente",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Scheduled,
            Schedule = "0 8 1 * *",
            RecurrenceFrequency = CertificationRecurrenceFrequencies.Monthly,
            RecurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
            RecurrenceDayOfMonth = 1,
            RecurrenceMonthInterval = 1,
            RecurrenceStartLocal = new DateTime(2028, 1, 1, 8, 0, 0),
            RecurrenceRevision = 1,
            RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active,
            NextOccurrenceAt = ToSystemUtc(new DateTime(2028, 1, 1, 8, 0, 0))
        };
        db.Add(campaign);
        await db.SaveChangesAsync();

        var currentUser = new TestCurrentSysUserService();
        var queue = new ExecutionQueueService(db, currentUser);
        var campaignService = DispatchProxy.Create<ICertificationCampaignApplicationService, CampaignServiceProxy>();
        ((CampaignServiceProxy)(object)campaignService).Plan = new CertificationExecutionQueuePlan(
            campaign.Id,
            campaign.PublicId,
            new[] { new CertificationExecutionConnectorResource(21, Guid.NewGuid(), "CONN-AD", "Active Directory") });
        var audit = new RecordingAuditWriter();
        var coordinator = new ScheduledExecutionCoordinator(
            new EfApplicationDataSession(db),
            queue,
            null!,
            null!,
            null!,
            null!,
            campaignService,
            audit,
            new FixedTimeZoneProvider(TimeZoneInfo.Utc));
        var now = new DateTimeOffset(2028, 3, 15, 12, 0, 0, TimeSpan.Zero);

        var first = await coordinator.EnqueueDueCampaignRecurrencesAsync(now, CancellationToken.None);
        var repeated = await coordinator.EnqueueDueCampaignRecurrencesAsync(now, CancellationToken.None);

        Assert.Equal(1, first);
        Assert.Equal(0, repeated);
        var queued = Assert.Single(await db.ExecutionQueueItems.ToListAsync());
        Assert.Equal(CertificationCampaignQueueJobTypes.Execute, queued.JobType);
        Assert.Equal(ExecutionQueueNames.Certification, queued.QueueName);
        Assert.Equal(1, queued.MaxAttempts);
        Assert.Equal("CertificationRecurrenceScheduler", queued.RequestSource);
        using var payload = JsonDocument.Parse(queued.PayloadJson);
        Assert.Equal(3, payload.RootElement.GetProperty("recurrenceSequence").GetInt32());
        Assert.Equal(2, payload.RootElement.GetProperty("skippedOccurrences").GetInt32());
        Assert.Equal(1, payload.RootElement.GetProperty("recurrenceRevision").GetInt32());
        Assert.Equal(3, campaign.RecurrenceGeneratedOccurrences);
        Assert.Equal(ToSystemUtc(new DateTime(2028, 4, 1, 8, 0, 0)), campaign.NextOccurrenceAt);
        var campaignEvent = Assert.Single(await db.CertificationCampaignEvents.ToListAsync());
        Assert.Equal("RecurrenceOccurrenceQueued", campaignEvent.Stage);
        Assert.Equal("Warning", campaignEvent.Level);
        Assert.Equal(1, audit.WriteCount);
    }

    [Fact]
    public async Task SchedulerClosesAnAbandonedFinalOccurrenceWithoutCreatingADuplicateRun()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-REC-ABANDONED",
            Name = "Certificación recurrente abandonada",
            Description = "Prueba de recuperación",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Running,
            Schedule = "0 8 1 1 *",
            RecurrenceFrequency = CertificationRecurrenceFrequencies.Annual,
            RecurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
            RecurrenceDayOfMonth = 1,
            RecurrenceMonthInterval = 1,
            RecurrenceMonth = 1,
            RecurrenceStartLocal = new DateTime(2028, 1, 1, 8, 0, 0),
            RecurrenceMaxOccurrences = 1,
            RecurrenceRevision = 1,
            RecurrenceGeneratedOccurrences = 1,
            RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active,
            NextOccurrenceAt = null
        };
        db.Add(campaign);
        await db.SaveChangesAsync();
        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            ScheduledOccurrenceAt = new DateTimeOffset(2028, 1, 1, 8, 0, 0, TimeSpan.Zero),
            RecurrenceRevision = 1,
            RunNumber = "RUN-REC-ABANDONED",
            Status = CertificationCampaignRunStatuses.Running,
            StartedAt = new DateTimeOffset(2028, 1, 1, 8, 0, 0, TimeSpan.Zero)
        };
        db.Add(run);
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var coordinator = new ScheduledExecutionCoordinator(
            new EfApplicationDataSession(db),
            new ExecutionQueueService(db, new TestCurrentSysUserService()),
            null!,
            null!,
            null!,
            null!,
            null,
            audit);

        var recovered = await coordinator.RecoverAbandonedCampaignRecurrenceRunsAsync(
            new DateTimeOffset(2028, 1, 1, 9, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        Assert.Equal(1, recovered);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, run.Status);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Completed, campaign.RecurrenceStatus);
        Assert.Equal(CertificationCampaignStatuses.Failed, campaign.Status);
        Assert.Single(await db.CertificationCampaignRuns.ToListAsync());
        Assert.Equal("RecurrenceExecutionRecoveredAsFailed", Assert.Single(await db.CertificationCampaignEvents.ToListAsync()).Stage);
        Assert.Equal(1, audit.WriteCount);
    }

    [Fact]
    public async Task InvalidResponsiblePersonCreatesOneFailedRunAndDoesNotBlockFutureScheduling()
    {
        await using var db = CreateDatabase();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-REC-INACTIVE-OWNER",
            Name = "Certificación con responsable inactivo",
            Description = "Prueba de error gobernado",
            ScopeJson = "{\"scope\":\"frozen\"}",
            Status = CertificationCampaignStatuses.Scheduled,
            Schedule = "0 8 1 * *",
            RecurrenceFrequency = CertificationRecurrenceFrequencies.Monthly,
            RecurrenceDayMode = CertificationRecurrenceDayModes.DayOfMonth,
            RecurrenceDayOfMonth = 1,
            RecurrenceMonthInterval = 1,
            RecurrenceStartLocal = new DateTime(2028, 1, 1, 8, 0, 0),
            RecurrenceMaxOccurrences = 1,
            RecurrenceRevision = 1,
            RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active,
            NextOccurrenceAt = ToSystemUtc(new DateTime(2028, 1, 1, 8, 0, 0)),
            CompanyId = 44,
            OwnerPersonId = 55,
            EvaluationVersion = CertificationEvaluationVersions.Current
        };
        db.Add(campaign);
        await db.SaveChangesAsync();
        var campaignService = DispatchProxy.Create<ICertificationCampaignApplicationService, CampaignServiceProxy>();
        ((CampaignServiceProxy)(object)campaignService).Failure = new InvalidOperationException("La Persona responsable no tiene un Usuario del Sistema activo.");
        var audit = new RecordingAuditWriter();
        var coordinator = new ScheduledExecutionCoordinator(
            new EfApplicationDataSession(db),
            new ExecutionQueueService(db, new TestCurrentSysUserService()),
            null!,
            null!,
            null!,
            null!,
            campaignService,
            audit,
            new FixedTimeZoneProvider(TimeZoneInfo.Utc));

        var enqueued = await coordinator.EnqueueDueCampaignRecurrencesAsync(
            ToSystemUtc(new DateTime(2028, 1, 1, 8, 0, 0)).AddHours(1),
            CancellationToken.None);

        Assert.Equal(0, enqueued);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        var failedRun = Assert.Single(await db.CertificationCampaignRuns.ToListAsync());
        Assert.Equal(CertificationCampaignRunStatuses.Failed, failedRun.Status);
        Assert.Equal(campaign.EvaluationVersion, failedRun.EvaluationVersion);
        Assert.Equal(campaign.CompanyId, failedRun.CompanyIdSnapshot);
        Assert.Equal(campaign.OwnerPersonId, failedRun.OwnerPersonIdSnapshot);
        Assert.Equal(campaign.Schedule, failedRun.RecurrenceCronExpressionSnapshot);
        Assert.Equal(TimeZoneInfo.Utc.Id, failedRun.SystemTimeZoneIdSnapshot);
        Assert.Equal("{\"scope\":\"frozen\"}", failedRun.ScopeSnapshotJson);
        Assert.Equal(CertificationCampaignRecurrenceStatuses.Completed, campaign.RecurrenceStatus);
        Assert.Equal(CertificationCampaignStatuses.Failed, campaign.Status);
        Assert.Equal("RecurrenceOccurrenceRejected", Assert.Single(await db.CertificationCampaignEvents.ToListAsync()).Stage);
        Assert.Equal(1, audit.WriteCount);
    }

    [Fact]
    public async Task WorkerRoutesRecurringPayloadToTheIdempotentRecurringExecutionContract()
    {
        var campaignId = Guid.NewGuid();
        var occurrence = new DateTimeOffset(2028, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var campaignService = DispatchProxy.Create<ICertificationCampaignApplicationService, WorkerCampaignServiceProxy>();
        var proxy = (WorkerCampaignServiceProxy)(object)campaignService;
        proxy.Result = new CertificationCampaignRunResult(
            new CertificationCampaignRunSummary(
                Guid.NewGuid(), campaignId, "Campaña recurrente", "RUN-REC-WORKER",
                CertificationCampaignRunStatuses.PendingVerification, occurrence, occurrence,
                0, 0, 0, 0, 0, 0, 0, CertificationEvaluationVersions.Current, "Finalizada"),
            Array.Empty<CertificationEvaluation>(),
            Array.Empty<CertificationAccessDeviationView>(),
            Array.Empty<CertificationAccessRemediationView>(),
            Array.Empty<string>());
        var payloadJson = JsonSerializer.Serialize(new
        {
            campaignId,
            scheduledOccurrenceAt = occurrence,
            recurrenceRevision = 2
        });
        var runtime = new PassiveQueueRuntime();
        var context = new ExecutionQueueJobContext(
            QueueItem(payloadJson),
            QueuePayload.Parse(payloadJson),
            runtime);

        var result = await new CertificationCampaignQueueJobHandler(campaignService)
            .HandleAsync(context, CancellationToken.None);

        Assert.Equal(proxy.Result.Run, result);
        Assert.Equal(campaignId, proxy.CampaignId);
        Assert.Equal(occurrence, proxy.ScheduledOccurrenceAt);
        Assert.Equal(2, proxy.RecurrenceRevision);
        Assert.Equal("WindowsService", proxy.TriggerSource);
        Assert.Equal(new int?[] { 0, 65 }, runtime.Progress.Select(progress => progress.Percent));
        Assert.Equal("Evaluación iniciada", runtime.Progress[0].Message);
        Assert.Contains(runtime.Progress, progress => progress.Message == "Comparando accesos"
            && progress.Current == 5 && progress.Total == 10);
        Assert.Equal(5L, runtime.Progress[^1].Current);
        Assert.Equal(10L, runtime.Progress[^1].Total);
        Assert.Equal("Comparando accesos", runtime.Progress[^1].Message);
        Assert.All(runtime.Progress, progress => Assert.True(progress.Percent is >= 0 and < 100));
    }

    private static DateTimeOffset ToSystemUtc(DateTime local)
    {
        var value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(value, TimeSpan.Zero);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("certification-recurrence-scheduler-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "recurrence-scheduler-test";
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "SATAxisTest";
        public string CorrelationId => "recurrence-scheduler";
        public string RequestPath => "/worker/recurrence";
        public string HttpMethod => "WORKER";
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public int WriteCount { get; private set; }

        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            WriteCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeZoneProvider(TimeZoneInfo value) : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(value);
        }
        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken cancellationToken = default)
        {
            var utcNow = DateTimeOffset.UtcNow;
            return Task.FromResult(new SystemTimeZoneDescriptor(value.Id, value.DisplayName,
                SystemTimeZoneConversion.ToIanaId(value), "+00:00", utcNow, utcNow.UtcDateTime));
        }
    }

    private static ExecutionQueueItemDto QueueItem(string payloadJson)
    {
        return new(
            Id: 1,
            PublicId: Guid.NewGuid(),
            QueueName: ExecutionQueueNames.Certification,
            JobType: CertificationCampaignQueueJobTypes.Execute,
            OperationType: string.Empty,
            OperationVersion: 1,
            Status: ExecutionQueueStatuses.Running,
            Priority: "High",
            PriorityWeight: 25,
            PayloadJson: payloadJson,
            RequestSource: "CertificationRecurrenceScheduler",
            EntityType: nameof(CertificationCampaign),
            EntityId: 1,
            EntitySequence: null,
            PredecessorExecutionQueueItemId: null,
            ParentExecutionQueueItemId: null,
            CorrelationId: "recurrence-worker-test",
            AvailableAt: DateTimeOffset.UtcNow,
            StartedAt: DateTimeOffset.UtcNow,
            FinishedAt: null,
            LockedUntil: null,
            LockedByWorkerName: "test-worker",
            Attempts: 1,
            MaxAttempts: 1,
            LastHeartbeatAt: null,
            ProgressPercent: 0,
            ProgressCurrent: 0,
            ProgressTotal: 1,
            ProgressMessage: string.Empty,
            WaitingForExecutionQueueItemId: null,
            WaitingForResource: string.Empty,
            WaitingReasonCode: string.Empty,
            LastProgressAt: null,
            PauseRequested: false,
            PausedAt: null,
            PauseReason: string.Empty,
            CancelRequested: false,
            CancelRequestedAt: null,
            CancelReason: string.Empty,
            ResultJson: string.Empty,
            ErrorMessage: string.Empty);
    }

    private sealed class PassiveQueueRuntime : IExecutionQueueJobRuntime
    {
        public List<(int? Percent, long? Current, long? Total, string Message)> Progress { get; } = [];
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null
        )
        {
            Progress.Add((percent, current, total, message));
            return Task.CompletedTask;
        }
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private class CampaignServiceProxy : DispatchProxy
    {
        public CertificationExecutionQueuePlan Plan { get; set; } = null!;
        public Exception? Failure { get; set; }

        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args
        )
        {
            if (targetMethod?.Name == nameof(ICertificationCampaignApplicationService.GetExecutionQueuePlanAsync))
            {
                if (Failure is not null) throw Failure;
                return Task.FromResult(Plan);
            }
            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    private class WorkerCampaignServiceProxy : DispatchProxy
    {
        public CertificationCampaignRunResult Result { get; set; } = null!;
        public Guid CampaignId { get; private set; }
        public DateTimeOffset ScheduledOccurrenceAt { get; private set; }
        public int RecurrenceRevision { get; private set; }
        public string TriggerSource { get; private set; } = string.Empty;

        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args
        )
        {
            if (targetMethod?.Name == nameof(ICertificationCampaignApplicationService.ExecuteRecurringAsync))
            {
                CampaignId = (Guid)args![0]!;
                ScheduledOccurrenceAt = (DateTimeOffset)args[1]!;
                RecurrenceRevision = (int)args[2]!;
                TriggerSource = (string)args[3]!;
                var progressCallback = (Func<CertificationCampaignExecutionProgress, CancellationToken, Task>?)args[6];
                return ExecuteWithProgressAsync(progressCallback, (CancellationToken)args[4]!);
            }
            throw new NotSupportedException(targetMethod?.Name);
        }

        private async Task<CertificationCampaignRunResult> ExecuteWithProgressAsync(
            Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback,
            CancellationToken cancellationToken)
        {
            if (progressCallback is not null)
            {
                await progressCallback(new CertificationCampaignExecutionProgress(
                    65,
                    5,
                    10,
                    "Comparando accesos"), cancellationToken);
            }

            return Result;
        }
    }
}
