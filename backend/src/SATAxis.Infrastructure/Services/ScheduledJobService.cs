
using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ScheduledJobService : IScheduledJobService
{
    private readonly SataxisDbContext _db;
    private readonly IExecutionQueueService _queue;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IAuditWriter? _audit;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly IResourcePermissionEvaluator? _permissions;

    public ScheduledJobService(
        SataxisDbContext db,
        IExecutionQueueService queue,
        IAccessChangeTaskApplicationService? tasks = null,
        IAuditWriter? audit = null,
        ISystemTimeZoneProvider? systemTimeZone = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _queue = queue;
        _tasks = tasks;
        _audit = audit;
        _permissions = permissions;
        _systemTimeZone = systemTimeZone ?? new SystemTimeZoneProvider(new EfApplicationDataSession(db));
    }

    public async Task<ScheduledJobResponse> ToResponseAsync(
        ScheduledJob job,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { job }, cancellationToken)).Single();
    }

    public async Task<IReadOnlyList<ScheduledJobResponse>> ToResponsesAsync(
        IReadOnlyCollection<ScheduledJob> jobs,
        CancellationToken cancellationToken = default
    )
    {
        if (jobs.Count == 0)
        {
            return [];
        }

        var publicIds = jobs.ToDictionary(job => job.Id, job => job.PublicId);
        var connectorIdsByJob = jobs
            .Select(job => new { job.Id, ConnectorId = ConnectorIdFromParameters(job.ParametersJson) })
            .Where(item => item.ConnectorId.HasValue)
            .ToDictionary(item => item.Id, item => item.ConnectorId!.Value);
        var connectorIds = connectorIdsByJob.Values.Distinct().ToArray();
        var connectorNamesById = connectorIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _db.Connectors
                .IgnoreQueryFilters()
                .IgnoreAutoIncludes()
                .AsNoTracking()
                .Where(connector => !connector.IsDeleted && connectorIds.Contains(connector.PublicId))
                .ToDictionaryAsync(
                    connector => connector.PublicId,
                    connector => connector.Name,
                    cancellationToken);
        var operationsByJob = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ScheduledJobEntityType,
            publicIds,
            cancellationToken);

        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(ScheduledJob),
            publicIds, operationsByJob, cancellationToken);
        var grants = _permissions is null ? null
            : (await _permissions.ReadCurrentAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return jobs.Select(job =>
        {
            var operations = operationsByJob.GetValueOrDefault(job.Id) ?? [];
            var deletion = operations.FirstOrDefault(IsActiveDeletion);
            var connectorId = connectorIdsByJob.GetValueOrDefault(job.Id);
            var connectorName = connectorId == Guid.Empty
                ? string.Empty : connectorNamesById.GetValueOrDefault(connectorId) ?? string.Empty;
            return new ScheduledJobResponse(
                job.PublicId,
                job.Code,
                job.Name,
                job.JobType,
                job.ScheduleType,
                job.CronExpression,
                job.ParametersJson,
                connectorId == Guid.Empty ? null : connectorId,
                connectorName,
                job.IsEnabled,
                job.Status,
                job.LastRunAt,
                job.NextRunAt,
                job.LastResultMessage,
                job.CreatedAt,
                job.UpdatedAt,
                job.DeletedAt,
                job.IsDeleted,
                deletion is not null,
                deletion?.TaskId,
                operations,
                job.RowVersion, job.NotificationRecipientUserIds.ToArray())
            {
                PendingOperations = pendingOperations.GetValueOrDefault(job.Id) ?? [],
                CanConfigureReport = ReportService.CanConfigureScheduledReport(job, grants)
            };
        }).ToArray();
    }

    private static Guid? ConnectorIdFromParameters(string parametersJson)
    {
        try
        {
            var raw = JsonNode.Parse(parametersJson)?["connectorId"]?.GetValue<string>();
            return Guid.TryParse(raw, out var connectorId) ? connectorId : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private async Task<OperationResult<ScheduledJob>> ValidateConfigurationAsync(ScheduledJob current, PutScheduledJobRequest request, CancellationToken ct)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
            var incoming = request.ToEntity();
            if (incoming.NotificationRecipientUserIds.Any(id => id == Guid.Empty)
                || await _db.SysUsers.CountAsync(user => incoming.NotificationRecipientUserIds.Contains(user.PublicId), ct) != incoming.NotificationRecipientUserIds.Count)
                return OperationResult<ScheduledJob>.Validation("Los destinatarios deben ser Usuarios del Sistema existentes.");
            if (incoming.NotificationRecipientUserIds.SequenceEqual(current.NotificationRecipientUserIds.Order()))
                incoming.NotificationRecipientUserIds = current.NotificationRecipientUserIds.ToList();
            var beforeParameters = JsonNode.Parse(current.ParametersJson);
            var afterParameters = JsonNode.Parse(incoming.ParametersJson)!;
            if ((incoming.ParametersJson != current.ParametersJson || request.RequestedProperties?.Contains("parametersJson") == true)
                && afterParameters["daysOfWeek"] is { } days
                && (days is not JsonArray selectedDays || !ValidScheduledDays(selectedDays)))
                return OperationResult<ScheduledJob>.Validation("Los días de la semana deben ser válidos y no repetidos.");
            if (JsonNode.DeepEquals(ScheduledParametersForComparison(beforeParameters), ScheduledParametersForComparison(afterParameters)))
                incoming.ParametersJson = current.ParametersJson;
            if (incoming.CronExpression.Length > 0
                && (incoming.CronExpression != current.CronExpression || request.RequestedProperties?.Contains("cronExpression") == true))
            {
                try { SystemCronSchedule.Validate(incoming.CronExpression); }
                catch (InvalidOperationException error) { return OperationResult<ScheduledJob>.Validation(error.Message); }
                if (SystemCronSchedule.Equivalent(current.CronExpression, incoming.CronExpression))
                    incoming.CronExpression = current.CronExpression;
            }
            // La comprobación de trabajos activos y la propuesta usan la misma definición.
            var intent = PartialUpdateContract<PutScheduledJobRequest>.Describe(ToJobPut(JobDefinition(current), current.RowVersion),
                ToJobPut(JobDefinition(incoming), incoming.RowVersion), JobModelJson, request.RequestedProperties);
            if ((incoming.IsEnabled || incoming.JobType != current.JobType)
                && incoming.JobType is not ("Report" or "ConnectorRead"))
                return OperationResult<ScheduledJob>.Validation("El tipo de proceso no tiene un ejecutor habilitado.");
            if (incoming.JobType == "ConnectorRead")
            {
                var connectorId = ScheduledJobQueueRequestFactory.RequireConnectorId(incoming.ParametersJson, incoming.Code);
                if (connectorId == Guid.Empty || !await _db.Connectors.AnyAsync(connector => connector.PublicId == connectorId, ct))
                    return OperationResult<ScheduledJob>.Validation("El Conector del proceso no existe o está eliminado.");
            }
            if (intent.ChangedProperties.Any(field => field != "name") && await ExecutionQueueDependencyQuery.ReadCommitted(_db).AnyAsync(item =>
                item.JobType == ExecutionQueueTypes.ScheduledJob && item.EntityType == nameof(ScheduledJob) && item.EntityId == current.Id
                && (item.Status == ExecutionQueueStatuses.Queued || item.Status == ExecutionQueueStatuses.Scheduled
                    || item.Status == ExecutionQueueStatuses.Running || item.Status == ExecutionQueueStatuses.Retry
                    || item.Status == ExecutionQueueStatuses.Paused), ct))
                return OperationResult<ScheduledJob>.Conflict("El proceso tiene una ejecución pendiente o en curso. Espere su finalización antes de cambiar la configuración.");

            incoming.Status = current.Status;
            incoming.LastRunAt = current.LastRunAt;
            incoming.LastResultMessage = current.LastResultMessage;
            incoming.NextRunAt = current.NextRunAt;
            var scheduleChanged = current.CreationPending || incoming.IsEnabled && current.NextRunAt is null && incoming.ScheduleType != "Manual"
                || incoming.ScheduleType != current.ScheduleType || incoming.CronExpression != current.CronExpression
                || !JsonNode.DeepEquals(beforeParameters?["startDate"], afterParameters["startDate"])
                || !JsonNode.DeepEquals(beforeParameters?["startTime"], afterParameters["startTime"]);
            if (scheduleChanged)
            {
                try { incoming.NextRunAt = await ResolveFirstRunAsync(incoming, afterParameters, ct); }
                catch (Exception error) when (error is InvalidOperationException or FormatException)
                { return OperationResult<ScheduledJob>.Validation(error.Message); }
            }
        return OperationResult<ScheduledJob>.Success(incoming);
    }

    private static bool ValidScheduledDays(JsonArray days)
    {
        string[] allowed = ["MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN"];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return days.All(node => node is JsonValue value && value.TryGetValue<string>(out var day)
            && allowed.Contains(day) && seen.Add(day));
    }

    private static JsonNode? ScheduledParametersForComparison(JsonNode? parameters)
    {
        var projected = parameters?.DeepClone();
        if (projected is JsonObject obj && obj["daysOfWeek"] is JsonArray days && ValidScheduledDays(days))
            obj["daysOfWeek"] = new JsonArray(days.Select(day => day!.GetValue<string>())
                .Order(StringComparer.Ordinal).Select(day => (JsonNode?)JsonValue.Create(day)).ToArray());
        return projected;
    }

    private async Task<DateTimeOffset?> ResolveFirstRunAsync(ScheduledJob job, JsonNode parameters, CancellationToken cancellationToken)
    {
        if (job.ScheduleType == "Manual") return null;
        var date = parameters["startDate"]?.GetValue<string>();
        var time = parameters["startTime"]?.GetValue<string>();
        if (!DateTime.TryParseExact($"{date}T{time}", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            throw new InvalidOperationException("La programación requiere fecha y hora inicial válidas.");
        var zone = await _systemTimeZone.GetAsync(cancellationToken);
        var start = SystemTimeZoneConversion.ResolveLocal(local, zone).OccursAtUtc;
        if (job.ScheduleType is "Once" or "Hourly") return start;
        if (string.IsNullOrWhiteSpace(job.CronExpression))
            throw new InvalidOperationException("La programación recurrente requiere una expresión cron.");
        // Se deriva la primera ocurrencia; el cliente nunca escribe el cursor del planificador.
        return SystemCronSchedule.GetNextOccurrence(job.CronExpression, start.AddMinutes(-1), zone)
            ?? throw new InvalidOperationException("La programación no tiene una ocurrencia válida.");
    }

    public Task<UseCaseResponse> DeleteAsync(Guid id, CancellationToken cancellationToken = default, string? operationReason = null)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? DeleteLocalScheduledJobAsync(id, operationReason, key, cancellationToken)
            : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var mode = await RequireLifecycleTasks().ResolveActionExecutionModeAsync(nameof(ScheduledJob), ExecutionOperationTypes.Delete, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(ScheduledJob), ExecutionOperationTypes.Delete)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            return mode == ActionExecutionModes.Immediate
                ? await ApplyDeleteAsync(id, null, null, ct, reason, requirements)
                : await PrepareGovernedDeleteAsync(id, ct, reason, requirements);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> ApplyDeleteByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.ScheduledJobs.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }

        var taskId = await PendingDeletionTaskIdAsync(internalId.Value, cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = ModelActionExecutionPolicies.ScheduledJobEntityType,
                deletionTaskId = taskId,
                message = "El proceso programado tiene una eliminación pendiente y no puede modificarse ni ejecutarse."
            })
            : null;
    }

    public async Task DecorateDeletionStateAsync(
        IReadOnlyCollection<ScheduledJob> jobs,
        CancellationToken cancellationToken = default
    )
    {
        if (jobs.Count == 0)
        {
            return;
        }

        var publicIds = jobs.ToDictionary(job => job.Id, job => job.PublicId);
        var operationsByJob = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ScheduledJobEntityType,
            publicIds,
            cancellationToken);

        foreach (var job in jobs)
        {
            var deletion = (operationsByJob.GetValueOrDefault(job.Id) ?? [])
                .FirstOrDefault(IsActiveDeletion);
            job.DeletionPending = deletion is not null;
            job.DeletionTaskId = deletion?.TaskId;
        }
    }

    private static bool IsActiveDeletion(GovernedOperationSummaryDto operation)
    {
        return operation.OperationType == ExecutionOperationTypes.Delete
            && (operation.BlocksEntityOperations);
    }

    public Task<UseCaseResponse> EnableAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return SetEnabledAsync(id, true, cancellationToken, operationReason);
    }
    public Task<UseCaseResponse> DisableAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return SetEnabledAsync(id, false, cancellationToken, operationReason);
    }

    public Task<ScheduledJobRunDto?> RunNowAsync(Guid id, CancellationToken cancellationToken = default)
        => RunNowCoreAsync(id, null, cancellationToken);

    public async Task<ScheduledJobRunDto?> RunAuthorizedByInternalTaskIdAsync(Guid id, long taskId, CancellationToken cancellationToken = default)
    {
        var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        if (origin.EntityType != nameof(ScheduledJob) || origin.JobType != ExecutionQueueTypes.OperationalCatalogLifecycle
            || origin.OperationType != ExecutionOperationTypes.RunManually || origin.Status != ExecutionQueueStatuses.Running)
            throw new InvalidOperationException("La tarea no autoriza la ejecución manual del proceso.");
        var jobId = await _db.ScheduledJobs.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(cancellationToken);
        if (origin.EntityId != jobId) throw new InvalidOperationException("La autorización corresponde a otro proceso programado.");
        await ModelChangeApprovalGate.RequireAsync(_db, taskId, cancellationToken);
        return await RunNowCoreAsync(id, taskId, cancellationToken);
    }

    private async Task<ScheduledJobRunDto?> RunNowCoreAsync(Guid id, long? originId, CancellationToken cancellationToken)
    {
        var job = await _db.ScheduledJobs.FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (job is null)
        {
            return null;
        }

        if (job.CreationPending) throw new InvalidOperationException("El alta del proceso programado todavía no fue aplicada; no puede ejecutarse.");
        var activeItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(x => !x.IsDeleted
                && x.JobType == ExecutionQueueTypes.ScheduledJob
                && x.EntityType == nameof(ScheduledJob)
                && x.EntityId == job.Id
                && (x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Running
                    || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Paused))
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        long executionQueueItemId;
        Guid executionQueueItemPublicId;
        string queueStatus;
        if (activeItem is null)
        {
            var enqueuedItem = await _queue.EnqueueAsync(
                ScheduledJobQueueRequestFactory.Create(job, originId.HasValue ? "SATAxis.EjecucionManualAutorizada" : "SATAxis.Api")
                    with { InternalParentExecutionQueueItemId = originId },
                cancellationToken);
            executionQueueItemId = enqueuedItem.Id;
            executionQueueItemPublicId = enqueuedItem.PublicId;
            queueStatus = enqueuedItem.Status;
        }
        else
        {
            executionQueueItemId = activeItem.Id;
            executionQueueItemPublicId = activeItem.PublicId;
            queueStatus = activeItem.Status;
        }

        job.Status = "Queued";
        job.LastResultMessage = activeItem is null
            ? "Proceso en espera de ejecución por el Worker."
            : "El proceso ya estaba en espera de ejecución por el Worker.";
        await _db.SaveChangesAsync(cancellationToken);
        return new ScheduledJobRunDto(
            Guid.Empty,
            job.PublicId,
            job.Status,
            job.LastResultMessage,
            CompactJsonSerializer.Serialize(new
            {
                job.Code,
                job.JobType,
                executionQueueItemId,
                executionQueueItemPublicId,
                queueStatus
            }));
    }

    public async Task<ScheduledQueueOverviewDto> GetQueueOverviewAsync(
        bool paused,
        CancellationToken cancellationToken = default
    )
        => await GetQueueOverviewAsync(paused, new ScheduledQueueQueryRequest(), cancellationToken);

    private async Task<ScheduledQueueOverviewDto> GetLegacyQueueOverviewAsync(
        bool paused,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var jobs = await _db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.IsEnabled ? 0 : 1)
            .ThenBy(x => x.NextRunAt ?? DateTimeOffset.MaxValue)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var governedByJob = (await ToResponsesAsync(jobs, cancellationToken))
            .ToDictionary(response => response.Id);

        var items = jobs.Select(x =>
        {
            var governed = governedByJob[x.PublicId];
            return new ScheduledQueueItemDto(
                x.PublicId,
                x.Name,
                x.JobType,
                x.ScheduleType,
                x.IsEnabled,
                x.NextRunAt,
                x.LastRunAt,
                x.LastResultMessage,
                x.Status,
                paused ? "Cola pausada" : x.IsEnabled ? (x.NextRunAt != null && x.NextRunAt <= now ? "Listo para ejecutar" : "En espera") : "Deshabilitado",
                x.Status == ExecutionQueueStatuses.Running,
                !governed.DeletionPending,
                x.IsEnabled && !paused && !governed.DeletionPending && governed.CanConfigureReport,
                "ScheduledJob",
                governed.DeletionPending,
                governed.GovernedOperations) { CanConfigureReport = governed.CanConfigureReport };
        }).ToList();

        var scheduledRuns = await _db.ScheduledJobRuns.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running)
            .OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var scheduledJobInternalIds = scheduledRuns.Select(x => x.ScheduledJobId).Distinct().ToArray();
        var scheduledJobPublicIds = scheduledJobInternalIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await _db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking()
                .Where(x => scheduledJobInternalIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var running = scheduledRuns.Select(x => new ScheduledRunningItemDto(
            x.PublicId,
            scheduledJobPublicIds.TryGetValue(x.ScheduledJobId, out var scheduledJobPublicId) ? scheduledJobPublicId : null,
            x.StartedAt,
            x.Status,
            x.ResultMessage,
            x.DetailsJson,
            "ScheduledJob")).ToList();

        var activeStatuses = new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Paused };
        var certificationRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.QueueName == "certification" && activeStatuses.Contains(x.Status))
            .OrderBy(x => x.Status == ExecutionQueueStatuses.Running ? 0 : 1).ThenBy(x => x.AvailableAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var runIds = certificationRows.Where(x => x.EntityType == nameof(CertificationCampaignRun) && x.EntityId.HasValue)
            .Select(x => x.EntityId!.Value).Distinct().ToArray();
        var runCampaignIds = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(x => runIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.CertificationCampaignId, cancellationToken);
        var campaignIds = certificationRows.Where(x => x.EntityType != nameof(CertificationCampaignRun) && x.EntityId.HasValue)
            .Select(x => x.EntityId!.Value).Concat(runCampaignIds.Values).Distinct().ToList();
        var names = campaignIds.Count == 0
            ? new Dictionary<long, string>()
            : await _db.CertificationCampaigns.IgnoreQueryFilters().AsNoTracking().Where(x => campaignIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        foreach (var x in certificationRows)
        {
            var campaignId = x.EntityId;
            if (x.EntityType == nameof(CertificationCampaignRun))
                campaignId = x.EntityId.HasValue && runCampaignIds.TryGetValue(x.EntityId.Value, out var parentId) ? parentId : null;
            var name = campaignId.HasValue && names.TryGetValue(campaignId.Value, out var campaignName) ? campaignName : (!string.IsNullOrWhiteSpace(x.ProgressMessage) ? x.ProgressMessage : "Certificación");
            var queueState = paused ? "Cola pausada" : x.Status == ExecutionQueueStatuses.Running ? "En ejecución" : x.Status == ExecutionQueueStatuses.Paused ? "Pausado" : x.Status == ExecutionQueueStatuses.Scheduled || x.AvailableAt > now ? "En espera" : "Listo para ejecutar";
            items.Add(new ScheduledQueueItemDto(x.PublicId, name, "Certification", x.Status == ExecutionQueueStatuses.Scheduled || x.AvailableAt > now ? "Programada" : "Manual", !x.CancelRequested, x.AvailableAt, x.StartedAt, !string.IsNullOrWhiteSpace(x.ErrorMessage) ? x.ErrorMessage : x.ProgressMessage, x.Status, queueState, x.Status == ExecutionQueueStatuses.Running, false, false, "ExecutionQueue"));
            if (x.Status == ExecutionQueueStatuses.Running)
            {
                running.Add(new ScheduledRunningItemDto(x.PublicId, null, x.StartedAt, x.Status, x.ProgressMessage, x.PayloadJson, "ExecutionQueue"));
            }
        }
        return new ScheduledQueueOverviewDto(items.Count, items, running, paused, paused ? "Cola pausada: no se tomarán nuevas ejecuciones hasta reactivar." : "Cola operativa unificada: procesos programados y trabajos reales del Worker.");
    }

    public async Task<ScheduledJobRunHistoryDto?> GetRunsAsync(
        Guid id,
        int pageSize,
        CancellationToken cancellationToken = default,
        int page = 1,
        string? sortBy = null,
        string? sortDir = null
    )
    {
        pageSize = Math.Clamp(pageSize, 1, 200);
        var job = await _db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (job is null)
        {
            return null;
        }
        var query = _db.ScheduledJobRuns.IgnoreQueryFilters().AsNoTracking().Where(x => x.ScheduledJobId == job.Id && !x.IsDeleted);
        var total = await query.CountAsync(cancellationToken);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        System.Linq.Expressions.Expression<Func<ScheduledJobRun, string>> stateLabel = x =>
            x.Status == "Idle" ? "En espera" : x.Status == "Queued" ? "En cola" : x.Status == "Scheduled" ? "Programado"
            : x.Status == "Ready" ? "Listo para ejecutar" : x.Status == "Running" ? "En ejecución"
            : x.Status == "Completed" ? "Completado" : x.Status == "CompletedWithWarnings" ? "Completado con advertencias"
            : x.Status == "Failed" ? "Fallido" : x.Status == "Paused" ? "Pausado" : x.Status == "Disabled" ? "Deshabilitado"
            : x.Status == "Cancelled" ? "Cancelado" : x.Status == "Retry" ? "En reintento" : x.Status ?? "En espera";
        var ordered = sortBy?.ToLowerInvariant() switch
        {
            "status" => descending ? query.OrderBy(x => x.Status == "").ThenByDescending(stateLabel).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Status == "").ThenBy(stateLabel).ThenBy(x => x.Id),
            "startedat" => descending ? query.OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.StartedAt).ThenBy(x => x.Id),
            "finishedat" => descending
                ? query.OrderBy(x => x.FinishedAt == null).ThenByDescending(x => x.FinishedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.FinishedAt == null).ThenBy(x => x.FinishedAt).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id)
        };
        // Resultado muestra primero el error/resumen del detalle; ordenar ese texto completo antes de paginar.
        var rows = string.Equals(sortBy, "result", StringComparison.OrdinalIgnoreCase)
            ? await _db.ScheduledJobRuns.FromSqlInterpolated($$"""
                SELECT run.* FROM sataxis.ScheduledJobRun run
                OUTER APPLY OPENJSON(CASE WHEN ISJSON(run.DetailsJson)=1 AND LEFT(LTRIM(run.DetailsJson),1)=N'{' THEN run.DetailsJson ELSE N'{}' END)
                    WITH (ErrorMessage nvarchar(max) '$.error', SummaryMessage nvarchar(max) '$.summary') detail
                CROSS APPLY (SELECT COALESCE(NULLIF(detail.ErrorMessage,N''),NULLIF(detail.SummaryMessage,N''),run.ResultMessage,N'') DisplayMessage) visible
                WHERE run.ScheduledJobId={{job.Id}} AND run.IsDeleted=0
                ORDER BY CASE WHEN NULLIF(LTRIM(RTRIM(visible.DisplayMessage)),N'') IS NULL THEN 1 ELSE 0 END,
                    CASE WHEN {{descending}}=0 THEN visible.DisplayMessage END ASC,
                    CASE WHEN {{descending}}=1 THEN visible.DisplayMessage END DESC,run.Id
                OFFSET {{(page - 1) * pageSize}} ROWS FETCH NEXT {{pageSize}} ROWS ONLY
                """).IgnoreQueryFilters().AsNoTracking().ToListAsync(cancellationToken)
            : await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var pending = await ScheduledRunPendingOperationSummaryQuery.LoadAsync(_db, rows, cancellationToken);
        return new ScheduledJobRunHistoryDto(job.PublicId, job.Name, job.JobType, job.Status,
            rows.Select(x => new ScheduledJobRunHistoryItemDto(x.PublicId, x.StartedAt, x.FinishedAt, x.Status, x.ResultMessage, x.DetailsJson)
                { PendingOperations = pending.GetValueOrDefault(x.Id) ?? [] }).ToList(), total, page, pageSize);
    }

    private async Task<UseCaseResponse> SetEnabledAsync(Guid id, bool enabled, CancellationToken cancellationToken, string? operationReason)
    {
        var submissionKey = LocalModelChangeCatalog.SubmissionKey(_tasks);
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var current = await _db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (current is null) return UseCaseResponse.NotFound("No se encontró el proceso programado.");
            var definition = JobDefinition(current) with { IsEnabled = enabled };
            return await SaveJobConfigurationAsync(id, ToJobPut(definition, current.RowVersion, operationReason), ct, submissionKey);
        }, cancellationToken, IsolationLevel.Serializable);
        return submissionKey.HasValue ? await CompleteLocalDefinitionAsync(result, existing: true, cancellationToken) : result;
    }

    internal async Task<UseCaseResponse> DeleteLocalScheduledJobAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(ScheduledJob), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)RequireLifecycleTasks()).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalScheduledJobDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<ScheduledJob>(_db, request,
            () => ApplyDeleteAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedDeleteAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var job = await _db.ScheduledJobs.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (job is null)
            {
                return UseCaseResponse.NotFound("No se encontró el proceso programado.");
            }
            if (job.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = job.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(job.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(job.PublicId, pendingTaskId.Value);
            }

            if (await HasJobModelPendingAsync(job.Id, null, ct))
                return UseCaseResponse.Conflict("La entidad tiene una propuesta de cambio pendiente.");

            var blocked = await ValidateDeleteBlockersAsync(job, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = Snapshot(job);
            var after = before with { IsDeleted = true };
            var prepared = await LocalCatalogDeletion.PrepareAsync(RequireLifecycleTasks(), job, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.ScheduledJobEntityType,
                    job.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar proceso programado",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion"),
                ct);
            if (prepared.Value is not AccessChangeTaskDto task || (int)prepared.Status >= 400)
                throw new InvalidOperationException("No se pudo registrar la eliminación gobernada.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<ScheduledJob>(_db, taskId, job.Id, ct);
            }
            await RequiredJobAudit().WriteCapturedOperationReasonAsync("RequestScheduledJobDeletion", nameof(ScheduledJob), job.PublicId,
                before, after, operationReason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var job = publicId.HasValue
                ? await _db.ScheduledJobs.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.ScheduledJobs.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (job is null)
            {
                return UseCaseResponse.NotFound("No se encontró el proceso programado.");
            }
            await _db.Entry(job).ReloadAsync(ct);
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            if (executionQueueItemId.HasValue)
            {
                var evidence = await _db.AccessChangeEntitySnapshots.AsNoTracking()
                    .SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId && !x.IsDeleted, ct);
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId,
                    nameof(ScheduledJob), job.Id, ExecutionQueueTypes.OperationalCatalogLifecycle,
                    evidence.AfterJson, [ExecutionOperationTypes.Delete], ct);
                if (checkpoint.Applied) return UseCaseResponse.Ok(new { deleted = true, id = job.PublicId, executionQueueItemId });
                checkpoint.RequireVersion(job.RowVersion);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(Snapshot(job)), evidence.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(Snapshot(job) with { IsDeleted = true }), evidence.AfterJson);
            }
            var inherited = local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason;
            var reusedReasonContext = inherited?.Context;
            if (inherited is not null) operationReason = inherited.Reason;
            if (executionQueueItemId.HasValue)
            {
                var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == executionQueueItemId.Value).Select(x => new { x.PublicId, x.PayloadJson }).SingleAsync(ct);
                reusedReasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                    ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de eliminación del proceso.");
                using var payload = JsonDocument.Parse(task.PayloadJson);
                operationReason = payload.RootElement.TryGetProperty("reason", out var saved) && saved.ValueKind == JsonValueKind.String
                    ? saved.GetString() : null;
            }
            if (local is null && !executionQueueItemId.HasValue && !job.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(ScheduledJob), job.Id, ct);
            if (await HasJobModelPendingAsync(job.Id, executionQueueItemId, ct))
                return UseCaseResponse.Conflict("La entidad tiene otra propuesta de cambio pendiente.");
            if (job.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = job.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateDeleteBlockersAsync(job, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = Snapshot(job);
            LocalCatalogDeletion.Require(local, job, before, before with { IsDeleted = true });
            job.IsDeleted = true;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);

            if (_audit is not null)
            {
                if (reusedReasonContext is not null)
                    await _audit.WriteOperationReasonAsync("Delete", nameof(ScheduledJob), job.PublicId, before,
                        new { snapshot = Snapshot(job), executionQueueItemId }, operationReason ?? string.Empty,
                        reusedReasonContext, ct, module: "IAM", category: "Procesos programados",
                        message: "Se eliminó lógicamente el proceso programado sin cambiar su configuración, estado ni ejecuciones históricas.");
                else
                    await _audit.WriteCapturedOperationReasonAsync("Delete", nameof(ScheduledJob), job.PublicId, before,
                        new { snapshot = Snapshot(job), executionQueueItemId }, operationReason ?? string.Empty,
                        requirements?.EffectiveMode == OperationReasonMode.Required, ct, module: "IAM", category: "Procesos programados",
                        message: "Se eliminó lógicamente el proceso programado sin cambiar su configuración, estado ni ejecuciones históricas.");
            }
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, job, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = job.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateDeleteBlockersAsync(
        ScheduledJob job,
        CancellationToken cancellationToken
    )
    {
        var activeQueueStatuses = new[]
        {
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Paused
        };
        var queuedCount = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.JobType == ExecutionQueueTypes.ScheduledJob
                             && x.EntityType == ModelActionExecutionPolicies.ScheduledJobEntityType
                             && x.EntityId == job.Id
                             && activeQueueStatuses.Contains(x.Status), cancellationToken);
        var runningCount = await _db.ScheduledJobRuns.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.ScheduledJobId == job.Id
                             && x.Status == ExecutionQueueStatuses.Running, cancellationToken);
        if (queuedCount == 0 && runningCount == 0)
        {
            return null;
        }

        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "scheduled-job-has-active-execution",
            entity = ModelActionExecutionPolicies.ScheduledJobEntityType,
            blockers = new[]
            {
                new { entity = nameof(ExecutionQueueItem), field = nameof(ExecutionQueueItem.EntityId), count = queuedCount },
                new { entity = nameof(ScheduledJobRun), field = nameof(ScheduledJobRun.ScheduledJobId), count = runningCount }
            }.Where(x => x.count > 0).ToArray(),
            message = "El proceso programado tiene una ejecución activa o en espera. Finalícela o cancélela antes de eliminarlo."
        });
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        long jobId,
        CancellationToken cancellationToken
    )
    {
        return await ScheduledJobDisplayOrdering.PendingDeletions(_db)
            .Where(x => x.EntityId == jobId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private IAccessChangeTaskApplicationService RequireLifecycleTasks()
    {
        return _tasks ?? throw new InvalidOperationException("El gobierno de procesos programados no está disponible.");
    }

    private static UseCaseResponse PendingDelete(
        Guid id,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.ScheduledJobEntityType,
            id,
            deletionTaskId = taskId,
            message = "El proceso programado ya tiene una eliminación pendiente."
        });
    }

    private static ScheduledJobSnapshot Snapshot(
        ScheduledJob job
    )
    {
        return new(
            job.Id,
            job.PublicId,
            job.Code,
            job.Name,
            job.JobType,
            job.ScheduleType,
            job.CronExpression,
            job.ParametersJson,
            job.NotificationRecipientUserIds.Order().ToArray(),
            job.CreationPending,
            job.IsEnabled,
            job.Status,
            job.LastRunAt,
            job.NextRunAt,
            job.LastResultMessage,
            job.IsDeleted);
    }

    private sealed record ScheduledJobSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string JobType,
        string ScheduleType,
        string CronExpression,
        string ParametersJson,
        IReadOnlyList<Guid> NotificationRecipientUserIds,
        bool CreationPending,
        bool IsEnabled,
        string Status,
        DateTimeOffset? LastRunAt,
        DateTimeOffset? NextRunAt,
        string LastResultMessage,
        bool IsDeleted
    );
}
