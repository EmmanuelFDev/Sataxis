using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using System.Text.Json;
using SATAxis.Application.Persistence;
using SATAxis.Application.Operations;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Implementación transaccional del planificador batch. Toda consulta y
/// persistencia queda encapsulada en Infrastructure.
/// </summary>
public sealed class ScheduledExecutionCoordinator : IScheduledExecutionCoordinator
{
    private static readonly string[] ActiveQueueStatuses =
    [
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Retry,
        ExecutionQueueStatuses.Paused
    ];
    private static readonly string[] TestDataScenarioJobTypes = TestDataQueueJobTypes.All.ToArray();
    private readonly IApplicationDataSession _data;
    private readonly IExecutionQueueService _queue;
    private readonly PersonAdditionalLaborRoleExpirationService _formalOrganizationExpiration;
    private readonly PersonOrganizationalAssignmentExpirationService _organizationalAssignmentExpiration;
    private readonly IAgileExpirationService _agileExpiration;
    private readonly AccountTechnicalPermissionAssignmentExpirationService _technicalPermissionExpiration;
    private readonly ICertificationCampaignApplicationService? _campaigns;
    private readonly IAuditWriter? _audit;
    private readonly ISystemTimeZoneProvider _systemTimeZone;

    public ScheduledExecutionCoordinator(
        IApplicationDataSession data,
        IExecutionQueueService queue,
        PersonAdditionalLaborRoleExpirationService formalOrganizationExpiration,
        PersonOrganizationalAssignmentExpirationService organizationalAssignmentExpiration,
        IAgileExpirationService agileExpiration,
        AccountTechnicalPermissionAssignmentExpirationService technicalPermissionExpiration,
        ICertificationCampaignApplicationService? campaigns = null,
        IAuditWriter? audit = null,
        ISystemTimeZoneProvider? systemTimeZone = null
    )
    {
        _data = data;
        _queue = queue;
        _formalOrganizationExpiration = formalOrganizationExpiration;
        _organizationalAssignmentExpiration = organizationalAssignmentExpiration;
        _agileExpiration = agileExpiration;
        _technicalPermissionExpiration = technicalPermissionExpiration;
        _campaigns = campaigns;
        _audit = audit;
        _systemTimeZone = systemTimeZone ?? new SystemTimeZoneProvider(data);
    }

    public async Task<int> EnqueueDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        var testDataScenarioOperationActive = await _data.QueryAll<ExecutionQueueItem>()
            .AnyAsync(x => !x.IsDeleted
                           && TestDataScenarioJobTypes.Contains(x.JobType)
                           && ActiveQueueStatuses.Contains(x.Status), cancellationToken);
        if (testDataScenarioOperationActive)
        {
            return 0;
        }

        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var jobs = await _data.QueryAll<ScheduledJob>()
            .Where(x => !x.IsDeleted
                && x.IsEnabled
                && x.NextRunAt != null
                && x.NextRunAt <= now
                && x.Status != "Running"
                && x.Status != "Queued"
                && !_data.QueryAll<ExecutionQueueItem>().Any(task =>
                    !task.IsDeleted
                    && task.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                    && task.EntityType == ModelActionExecutionPolicies.ScheduledJobEntityType
                    && task.OperationType == ExecutionOperationTypes.Delete
                    && task.EntityId == x.Id
                    && (task.Status == ExecutionQueueStatuses.Paused
                        || task.Status == ExecutionQueueStatuses.Scheduled
                        || task.Status == ExecutionQueueStatuses.Queued
                        || task.Status == ExecutionQueueStatuses.Retry
                        || task.Status == ExecutionQueueStatuses.Running)))
            .OrderBy(x => x.NextRunAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var enqueued = 0;
        foreach (var job in jobs)
        {
            var alreadyQueued = await _data.QueryAll<ExecutionQueueItem>()
                .AnyAsync(x => !x.IsDeleted
                    && x.JobType == ExecutionQueueTypes.ScheduledJob
                    && x.EntityType == "ScheduledJob"
                    && x.EntityId == job.Id
                    && (x.Status == ExecutionQueueStatuses.Queued
                        || x.Status == ExecutionQueueStatuses.Running
                        || x.Status == ExecutionQueueStatuses.Retry
                        || x.Status == ExecutionQueueStatuses.Paused),
                    cancellationToken);

            if (alreadyQueued)
            {
                job.Status = "Queued";
                continue;
            }

            await _queue.EnqueueAsync(
                ScheduledJobQueueRequestFactory.Create(job, "Scheduler"),
                cancellationToken);

            job.Status = "Queued";
            job.LastResultMessage = "Proceso en espera de ejecución por el Worker.";
            job.NextRunAt = CalculateNextRun(job, now, systemTimeZone);
            enqueued++;
        }

        if (jobs.Count > 0)
        {
            await _data.SaveChangesAsync(cancellationToken);
        }

        await RecoverAbandonedCampaignRecurrenceRunsAsync(now, cancellationToken);
        enqueued += await EnqueueDueCampaignRecurrencesAsync(now, cancellationToken);
        enqueued += await _formalOrganizationExpiration.DiscoverDueAsync(now, cancellationToken);
        enqueued += await _organizationalAssignmentExpiration.DiscoverDueAsync(now, cancellationToken);
        enqueued += await _agileExpiration.DiscoverDueAsync(now, cancellationToken);
        enqueued += await _technicalPermissionExpiration.DiscoverDueAsync(now, cancellationToken);
        return enqueued;
    }

    public async Task<int> RecoverAbandonedCampaignRecurrenceRunsAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var runIds = await _data.QueryAll<CertificationCampaignRun>()
            .Where(x => !x.IsDeleted
                && x.Status == CertificationCampaignRunStatuses.Running
                && x.ScheduledOccurrenceAt != null)
            .OrderBy(x => x.StartedAt)
            .Select(x => x.Id)
            .Take(20)
            .ToListAsync(cancellationToken);
        var recovered = 0;
        foreach (var runId in runIds)
        {
            var audit = await _data.ExecuteTransactionAsync(async ct =>
            {
                var run = await _data.QueryAll<CertificationCampaignRun>()
                    .FirstOrDefaultAsync(x => x.Id == runId && !x.IsDeleted, ct);
                if (run is null || run.Status != CertificationCampaignRunStatuses.Running)
                {
                    return (Recovered: false, TargetId: (Guid?)null, Details: (object?)null);
                }

                var hasActiveQueueItem = await _data.QueryAll<ExecutionQueueItem>()
                    .AnyAsync(x => !x.IsDeleted
                        && x.EntityType == nameof(CertificationCampaign)
                        && x.EntityId == run.CertificationCampaignId
                        && x.JobType == CertificationCampaignQueueJobTypes.Execute
                        && (x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Running
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Paused), ct);
                if (hasActiveQueueItem)
                {
                    return (Recovered: false, TargetId: (Guid?)null, Details: (object?)null);
                }

                var campaign = await _data.QueryAll<CertificationCampaign>()
                    .FirstOrDefaultAsync(x => x.Id == run.CertificationCampaignId && !x.IsDeleted, ct);
                if (campaign is null)
                {
                    return (Recovered: false, TargetId: (Guid?)null, Details: (object?)null);
                }

                run.Status = CertificationCampaignRunStatuses.Failed;
                run.FinishedAt = now;
                run.ErrorMessage = "El Worker se interrumpió antes de cerrar la ejecución recurrente. La ejecución quedó registrada como fallida y no se duplicará.";
                campaign.LastExecutionStatus = CertificationCampaignRunStatuses.Failed;
                campaign.LastExecutionSummaryJson = JsonSerializer.Serialize(new
                {
                    error = run.ErrorMessage,
                    run.RunNumber,
                    run.ScheduledOccurrenceAt,
                    run.RecurrenceRevision
                });
                if (campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active
                    && !campaign.NextOccurrenceAt.HasValue)
                {
                    campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Completed;
                    campaign.Status = CertificationCampaignStatuses.Failed;
                    campaign.EndDate = now;
                }
                else
                {
                    campaign.Status = campaign.RecurrenceStatus switch
                    {
                        CertificationCampaignRecurrenceStatuses.Active => CertificationCampaignStatuses.Scheduled,
                        CertificationCampaignRecurrenceStatuses.Paused => CertificationCampaignStatuses.Paused,
                        CertificationCampaignRecurrenceStatuses.Cancelled => CertificationCampaignStatuses.Cancelled,
                        _ => CertificationCampaignStatuses.Failed
                    };
                }
                _data.Update(run);
                _data.Update(campaign);
                var details = new
                {
                    run.RunNumber,
                    run.ScheduledOccurrenceAt,
                    run.RecurrenceRevision,
                    recoveredAt = now
                };
                _data.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    CertificationCampaignRunId = run.Id,
                    Stage = "RecurrenceExecutionRecoveredAsFailed",
                    Level = "Error",
                    Message = run.ErrorMessage,
                    DetailsJson = JsonSerializer.Serialize(details)
                });
                await _data.SaveChangesAsync(ct);
                return (Recovered: true, TargetId: (Guid?)run.PublicId, Details: (object?)details);
            }, cancellationToken);

            if (!audit.Recovered)
            {
                continue;
            }
            recovered++;
            if (_audit is not null)
            {
                await _audit.WriteAsync(
                    "CertificationCampaignRecurrenceExecutionRecoveredAsFailed",
                    nameof(CertificationCampaignRun),
                    audit.TargetId,
                    newValues: audit.Details,
                    result: "Failed",
                    justification: "Recuperación de una ejecución recurrente abandonada sin trabajo activo en el Worker.",
                    cancellationToken: cancellationToken);
            }
        }
        return recovered;
    }

    public async Task<int> EnqueueDueCampaignRecurrencesAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (_campaigns is null)
        {
            return 0;
        }
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var campaignIds = await _data.QueryAll<CertificationCampaign>()
            .Where(x => !x.IsDeleted
                && x.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active
                && x.NextOccurrenceAt != null
                && x.NextOccurrenceAt <= now)
            .OrderBy(x => x.NextOccurrenceAt)
            .Select(x => x.Id)
            .Take(20)
            .ToListAsync(cancellationToken);

        var enqueued = 0;
        foreach (var campaignId in campaignIds)
        {
            var audit = await _data.ExecuteTransactionAsync(async ct =>
            {
                var campaign = await _data.QueryAll<CertificationCampaign>()
                    .FirstOrDefaultAsync(x => x.Id == campaignId && !x.IsDeleted, ct);
                if (campaign is null
                    || campaign.RecurrenceStatus != CertificationCampaignRecurrenceStatuses.Active
                    || !campaign.NextOccurrenceAt.HasValue
                    || campaign.NextOccurrenceAt > now)
                {
                    return (Created: false, AuditAction: (string?)null, CampaignId: (Guid?)null, Details: (object?)null);
                }

                var alreadyQueued = await _data.QueryAll<ExecutionQueueItem>()
                    .AnyAsync(x => !x.IsDeleted
                        && x.JobType == CertificationCampaignQueueJobTypes.Execute
                        && x.EntityType == nameof(CertificationCampaign)
                        && x.EntityId == campaign.Id
                        && x.PayloadJson.Contains("\"scheduledOccurrenceAt\"")
                        && (x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Running
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Paused), ct);
                if (alreadyQueued)
                {
                    return (Created: false, AuditAction: (string?)null, CampaignId: (Guid?)null, Details: (object?)null);
                }

                var definition = new CertificationRecurrenceDefinition(
                    campaign.RecurrenceFrequency,
                    campaign.RecurrenceStartLocal ?? throw new InvalidOperationException("La campaña recurrente no tiene una fecha local inicial."),
                    Enum.TryParse<DayOfWeek>(campaign.RecurrenceWeekDay, out var weekDay) ? weekDay : null,
                    string.IsNullOrWhiteSpace(campaign.RecurrenceDayMode) ? null : campaign.RecurrenceDayMode,
                    campaign.RecurrenceDayOfMonth,
                    string.IsNullOrWhiteSpace(campaign.RecurrenceWeekOrdinal) ? null : campaign.RecurrenceWeekOrdinal,
                    campaign.RecurrenceMonthInterval,
                    campaign.RecurrenceMonth,
                    campaign.RecurrenceEndLocalDate,
                    campaign.RecurrenceMaxOccurrences);
                var validationError = CertificationRecurrenceSchedule.Validate(definition);
                if (validationError is not null)
                {
                    throw new InvalidOperationException(validationError);
                }
                if (!string.Equals(campaign.Schedule, CertificationRecurrenceSchedule.ToCronExpression(definition), StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("La expresión cron no coincide con la configuración recurrente auditada.");
                }

                var firstSequence = campaign.RecurrenceGeneratedOccurrences + 1;
                var dueWindow = CertificationRecurrenceSchedule.GetDueWindow(definition, firstSequence, now, systemTimeZone);
                var occurrence = dueWindow.LatestDue;
                if (occurrence is null)
                {
                    return (Created: false, AuditAction: (string?)null, CampaignId: (Guid?)null, Details: (object?)null);
                }

                CertificationExecutionQueuePlan plan;
                try
                {
                    plan = await _campaigns.GetExecutionQueuePlanAsync(campaign.PublicId, ct);
                    if (plan.Connectors.Count == 0)
                    {
                        throw new InvalidOperationException("La ocurrencia recurrente no tiene conectores activos para obtener evidencia.");
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or JsonException or ArgumentException)
                {
                    var error = string.IsNullOrWhiteSpace(exception.Message)
                        ? "La configuración vigente impidió iniciar la ocurrencia recurrente."
                        : exception.Message;
                    var failedRun = new CertificationCampaignRun
                    {
                        CertificationCampaignId = campaign.Id,
                        ScheduledOccurrenceAt = occurrence.OccursAtUtc,
                        RecurrenceRevision = campaign.RecurrenceRevision,
                        CompanyIdSnapshot = campaign.CompanyId,
                        OwnerPersonIdSnapshot = campaign.OwnerPersonId,
                        RecurrenceCronExpressionSnapshot = campaign.Schedule,
                        SystemTimeZoneIdSnapshot = systemTimeZone.Id,
                        RunNumber = ExecutionIdentifierGenerator.CreateCertificationRunNumber(),
                        Status = CertificationCampaignRunStatuses.Failed,
                        TriggerSource = "CertificationRecurrenceScheduler",
                        StartedAt = now,
                        FinishedAt = now,
                        EvaluationVersion = campaign.EvaluationVersion,
                        ScopeSnapshotJson = string.IsNullOrWhiteSpace(campaign.ScopeJson) ? "{}" : campaign.ScopeJson,
                        ErrorMessage = error,
                        SummaryJson = JsonSerializer.Serialize(new { error, occurrence.SequenceNumber, occurrence.OccursAtUtc, campaign.RecurrenceRevision })
                    };
                    _data.Add(failedRun);
                    campaign.RecurrenceGeneratedOccurrences = occurrence.SequenceNumber;
                    campaign.NextOccurrenceAt = dueWindow.Next?.OccursAtUtc;
                    campaign.StartDate = occurrence.OccursAtUtc;
                    campaign.LastExecutedAt = now;
                    campaign.LastExecutionStatus = CertificationCampaignRunStatuses.Failed;
                    campaign.LastExecutionSummaryJson = failedRun.SummaryJson;
                    campaign.UpdatedAt = now;
                    if (dueWindow.Next is null)
                    {
                        campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Completed;
                        campaign.Status = CertificationCampaignStatuses.Failed;
                        campaign.EndDate = now;
                    }
                    else
                    {
                        campaign.Status = CertificationCampaignStatuses.Scheduled;
                    }
                    _data.Update(campaign);
                    var failureDetails = new
                    {
                        failedRun.RunNumber,
                        occurrence.SequenceNumber,
                        occurrence.LocalDateTime,
                        occurrence.OccursAtUtc,
                        campaign.RecurrenceRevision,
                        systemTimeZoneId = systemTimeZone.Id,
                        error,
                        nextOccurrenceAt = dueWindow.Next?.OccursAtUtc
                    };
                    _data.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        CertificationCampaignRun = failedRun,
                        Stage = "RecurrenceOccurrenceRejected",
                        Level = "Error",
                        Message = $"La ocurrencia recurrente {occurrence.SequenceNumber} no pudo enviarse al Worker: {error}",
                        DetailsJson = JsonSerializer.Serialize(failureDetails)
                    });
                    await _data.SaveChangesAsync(ct);
                    return (
                        Created: false,
                        AuditAction: (string?)"CertificationCampaignRecurrenceOccurrenceRejected",
                        CampaignId: (Guid?)campaign.PublicId,
                        Details: (object?)failureDetails);
                }
                var resources = new List<EnqueueExecutionResourceRequest>
                {
                    new($"certification-campaign:{campaign.Id:D20}", $"la campaña de certificación {campaign.PublicId:D}")
                };
                resources.AddRange(plan.Connectors.Select(connector => new EnqueueExecutionResourceRequest(
                    $"certification-connector:{connector.ConnectorId:D20}",
                    $"la captura del Conector {connector.ConnectorCode} - {connector.ConnectorName}".TrimEnd(' ', '-'))));
                var payload = JsonSerializer.Serialize(new
                {
                    campaignId = campaign.PublicId,
                    campaignPublicId = campaign.PublicId,
                    scheduledOccurrenceAt = occurrence.OccursAtUtc,
                    recurrenceRevision = campaign.RecurrenceRevision,
                    recurrenceSequence = occurrence.SequenceNumber,
                    skippedOccurrences = dueWindow.SkippedBeforeLatest,
                    evidenceMode = "RequiredAndConsistent"
                });
                await _queue.EnqueueAsync(new EnqueueExecutionRequest(
                    JobType: CertificationCampaignQueueJobTypes.Execute,
                    QueueName: ExecutionQueueNames.Certification,
                    PayloadJson: payload,
                    Priority: "High",
                    PriorityWeight: 25,
                    AvailableAt: occurrence.OccursAtUtc,
                    RequestSource: "CertificationRecurrenceScheduler",
                    EntityType: nameof(CertificationCampaign),
                    InternalEntityId: campaign.Id,
                    MaxAttempts: 1,
                    Resources: resources), ct);

                campaign.RecurrenceGeneratedOccurrences = occurrence.SequenceNumber;
                campaign.NextOccurrenceAt = dueWindow.Next?.OccursAtUtc;
                campaign.StartDate = occurrence.OccursAtUtc;
                campaign.Status = CertificationCampaignStatuses.Scheduled;
                campaign.UpdatedAt = now;
                _data.Update(campaign);
                var details = new
                {
                    occurrence.SequenceNumber,
                    occurrence.LocalDateTime,
                    occurrence.OccursAtUtc,
                    campaign.RecurrenceRevision,
                    systemTimeZoneId = systemTimeZone.Id,
                    skippedOccurrences = dueWindow.SkippedBeforeLatest,
                    nextOccurrenceAt = dueWindow.Next?.OccursAtUtc
                };
                _data.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    Stage = "RecurrenceOccurrenceQueued",
                    Level = dueWindow.SkippedBeforeLatest == 0 ? "Information" : "Warning",
                    Message = dueWindow.SkippedBeforeLatest == 0
                        ? $"Ocurrencia recurrente {occurrence.SequenceNumber} enviada al Worker."
                        : $"Se omitieron {dueWindow.SkippedBeforeLatest} ocurrencias anteriores y se envió al Worker la ocurrencia {occurrence.SequenceNumber} más reciente.",
                    DetailsJson = JsonSerializer.Serialize(details)
                });
                await _data.SaveChangesAsync(ct);
                return (
                    Created: true,
                    AuditAction: (string?)"CertificationCampaignRecurrenceOccurrenceQueued",
                    CampaignId: (Guid?)campaign.PublicId,
                    Details: (object?)details);
            }, cancellationToken);

            if (audit.Created)
            {
                enqueued++;
            }
            if (_audit is not null && audit.AuditAction is not null)
            {
                await _audit.WriteAsync(
                    audit.AuditAction,
                    nameof(CertificationCampaign),
                    audit.CampaignId,
                    newValues: audit.Details,
                    result: audit.Created ? "Success" : "Failed",
                    justification: audit.Created
                        ? "Descubrimiento idempotente de una ocurrencia recurrente por SATAxis Worker."
                        : "La configuración vigente impidió iniciar la ocurrencia; se registró una ejecución fallida sin duplicados.",
                    cancellationToken: cancellationToken);
            }
        }
        return enqueued;
    }

    private static DateTimeOffset? CalculateNextRun(
        ScheduledJob job,
        DateTimeOffset now,
        TimeZoneInfo systemTimeZone
    )
    {
        var schedule = string.IsNullOrWhiteSpace(job.ScheduleType)
            ? "Manual"
            : job.ScheduleType.Trim();

        if (schedule.Equals("Once", StringComparison.OrdinalIgnoreCase))
        {
            job.IsEnabled = false;
            return null;
        }

        if (schedule.Equals("Hourly", StringComparison.OrdinalIgnoreCase))
        {
            return now.AddHours(1);
        }
        if (!string.IsNullOrWhiteSpace(job.CronExpression))
        {
            return SystemCronSchedule.GetNextOccurrence(job.CronExpression, now, systemTimeZone);
        }

        return job.NextRunAt.HasValue && job.NextRunAt.Value > now
            ? job.NextRunAt
            : null;
    }
}
