using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ScheduledJobService
{
    private static readonly JsonSerializerOptions JobModelJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] JobSaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];
    private static readonly string[] JobModelPendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    public Task<UseCaseResponse> CreateConfigurationAsync(ScheduledJob request, CancellationToken cancellationToken = default, string? operationReason = null)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(null, ToJobPut(JobDefinition(request), new byte[8], operationReason), key, cancellationToken)
            : SaveJobConfigurationAsync(null, ToJobPut(JobDefinition(request), new byte[8], operationReason), cancellationToken);

    public Task<UseCaseResponse> UpdateConfigurationAsync(Guid id, PutScheduledJobRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, request, key, cancellationToken)
            : SaveJobConfigurationAsync(id, request, cancellationToken);

    internal async Task<UseCaseResponse> SaveLocalDefinitionAsync(Guid? id, PutScheduledJobRequest request, Guid key, CancellationToken ct)
    {
        var result = await SaveJobConfigurationAsync(id, request, ct, key);
        return await CompleteLocalDefinitionAsync(result, id.HasValue, ct);
    }

    private async Task<UseCaseResponse> CompleteLocalDefinitionAsync(UseCaseResponse result, bool existing, CancellationToken ct)
    {
        if (result.Value is not ScheduledJobResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task } resource)
            return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, RequireLifecycleTasks(), task, ApplyLocalDefinitionAsync, ct);
        var current = await _db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.PublicId == resource.Id && !x.IsDeleted, ct);
        var response = (await ToResponseAsync(current, ct)) with { GovernedTask = applied };
        return existing ? UseCaseResponse.Ok(response) : UseCaseResponse.Created(response);
    }

    private Task<UseCaseResponse> SaveJobConfigurationAsync(Guid? id, PutScheduledJobRequest request, CancellationToken cancellationToken, Guid? submissionKey = null)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var current = id.HasValue ? await _db.ScheduledJobs.SingleOrDefaultAsync(x => x.PublicId == id, ct) : null;
            if (current is not null) await _db.Entry(current).ReloadAsync(ct);
            if (id.HasValue && (current is null || current.IsDeleted)) return UseCaseResponse.NotFound("No se encontró el proceso programado.");
            if (current is not null)
            {
                UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
                if (await HasJobModelPendingAsync(current.Id, null, ct)) return UseCaseResponse.Conflict("El proceso programado tiene una propuesta de definición pendiente.");
            }
            var draft = current is null || current.CreationPending;
            var validation = await ValidateConfigurationAsync(current ?? new ScheduledJob { JobType = "", ScheduleType = "", IsEnabled = false }, request, ct);
            if (validation.Status != OperationStatus.Success)
                return new UseCaseResponse(validation.Status == OperationStatus.Conflict ? UseCaseHttpStatus.Conflict : UseCaseHttpStatus.BadRequest,
                    new { message = validation.Error });
            var incoming = validation.Value!;
            if (await _db.ScheduledJobs.AnyAsync(x => (!id.HasValue || x.PublicId != id.Value) && x.Code == incoming.Code, ct))
                return UseCaseResponse.Conflict("Ya existe un proceso programado con ese Código.");
            var before = current is null ? null : JobDefinition(current);
            var after = JobDefinition(incoming);
            var intent = draft ? null : PartialUpdateContract<PutScheduledJobRequest>.Describe(ToJobPut(before!, current!.RowVersion),
                ToJobPut(after, current!.RowVersion), JobModelJson, request.RequestedProperties);
            var operations = draft ? [ExecutionOperationTypes.Create] : JobOperations(intent!, after);
            if (operations.Count == 0) return UseCaseResponse.Ok(await ToResponseAsync(current!, ct));
            var permissionOperations = draft && after.IsEnabled
                ? operations.Append(ExecutionOperationTypes.Activate).ToArray() : operations.ToArray();
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(ScheduledJob), permissionOperations, ct);
            if (_permissions is not null && (draft || operations.Contains(ExecutionOperationTypes.UpdateAttributes) || operations.Contains(ExecutionOperationTypes.Activate)))
            {
                var reportPermissions = ReportService.ScheduledReportPermissions(incoming);
                if (reportPermissions.Count > 0)
                {
                    await _permissions.RequireAsync(reportPermissions, ct);
                    requiredPermissions = requiredPermissions is null ? reportPermissions
                        : requiredPermissions.Concat(reportPermissions).Distinct(StringComparer.Ordinal).ToArray();
                }
            }
            if (current is not null) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(ScheduledJob), current.Id, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(ScheduledJob), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            var immediate = submissionKey is null;
            foreach (var operation in operations)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(ScheduledJob), operation, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            if (current is null)
            {
                incoming.IsEnabled = immediate && after.IsEnabled; incoming.CreationPending = !immediate;
                incoming.NextRunAt = immediate ? incoming.NextRunAt : null; _db.ScheduledJobs.Add(incoming); await _db.SaveChangesAsync(ct);
                current = incoming;
                await RequiredJobAudit().WriteCapturedOperationReasonAsync("Create", nameof(ScheduledJob), current.PublicId,
                    newValues: JobDefinition(current), justification: reason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                if (immediate)
                {
                    await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, operations, ct);
                    return UseCaseResponse.Created(await ToResponseAsync(current, ct));
                }
            }
            else if (immediate)
            {
                await ApplyJobConfigurationAsync(current, incoming, intent,
                    OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required), ct);
                var stored = await _db.ScheduledJobs.AsNoTracking().SingleAsync(x => x.Id == current.Id, ct);
                await RequiredJobAudit().WriteCapturedOperationReasonAsync("UpdateScheduledJobConfiguration", nameof(ScheduledJob), current.PublicId,
                    oldValues: before, newValues: JobDefinition(stored), justification: reason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, stored, operations, ct,
                    beforeValues: before, afterValues: JobDefinition(stored));
                return UseCaseResponse.Ok(await ToResponseAsync(stored, ct));
            }
            var command = new PrepareEntityAccessChangeTaskRequest(nameof(ScheduledJob), current.Id,
                ExecutionQueueTypes.OperationalCatalogLifecycle, operations[0], $"Guardar proceso programado {after.Name}",
                reason, draft ? "{}" : JsonSerializer.Serialize(before, JobModelJson),
                JsonSerializer.Serialize(after, JobModelJson), [], OperationVariant: "CatalogDefinition", ModelDefinitionJson: await JobDependenciesAsync(after, ct), UpdateIntent: intent,
                BaseRowVersion: draft ? null : Convert.ToBase64String(current.RowVersion), OperationTypes: operations,
                RequiredResourcePermissionKeys: requiredPermissions);
            AccessChangeTaskDto task;
            if (submissionKey is Guid key)
            {
                var service = (AccessChangeTaskApplicationService)RequireLifecycleTasks();
                var proposal = await service.RegisterLocalAsync(current, command, key, ct);
                task = await service.LocalDetailAsync(proposal, ct);
            }
            else
            {
                var prepared = await RequireLifecycleTasks().PrepareEntityAsync(command, ct);
                task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la propuesta de configuración.");
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<ScheduledJob>(_db, taskId, current.Id, ct);
            }
            await RequiredJobAudit().WriteCapturedChangeAsync("RequestScheduledJobChange", nameof(ScheduledJob), current.PublicId,
                before: draft ? null : before, after, context: new { TaskId = task.Id },
                justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se registró la configuración completa del proceso programado; sus datos de ejecución conservan su curso.");
            var response = (await ToResponseAsync(current, ct)) with { GovernedTask = task };
            return id.HasValue ? UseCaseResponse.Ok(response) : UseCaseResponse.Created(response);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyConfigurationByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(ScheduledJob), task.EntityId ?? 0,
                ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, JobSaveOperations, ct);
            if (checkpoint.Applied) return;
            await ApplySavedDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplySavedDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, ct);

    private async Task<string> ApplySavedDefinitionAsync(ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(ScheduledJob)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !JobSaveOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.ScheduledJobs.SingleAsync(x => x.Id == change.EntityId, ct);
        await _db.Entry(current).ReloadAsync(ct);
        var after = JsonSerializer.Deserialize<JobModelDefinition>(change.AfterJson, JobModelJson)
            ?? throw new InvalidOperationException("La tarea no conserva la configuración aprobada del proceso.");
        var update = GovernedModelUpdateIntent.Require<PutScheduledJobRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            change.RequireVersion(current.RowVersion);
            if (!current.CreationPending || current.IsEnabled) throw new InvalidOperationException("El alta del proceso no conserva su borrador inerte.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            // RowVersion también avanza por el Worker. La autoridad de edición es la definición congelada;
            // la escritura usa la versión actual y conserva el cursor y resultado operativos.
            change.RequireBaseVersion(update.Version);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(JobDefinition(current), JobModelJson), change.BeforeJson);
            change.RequireOperations(payload.RootElement, JobOperations(update.Intent!, after));
        }
        if (await HasJobModelPendingAsync(current.Id, change.JobId, ct)) throw new InvalidOperationException("El proceso tiene otra propuesta de configuración pendiente.");
        var frozenDependencies = payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}";
        GovernedModelUpdateIntent.RequireSameJson(await JobDependenciesAsync(after, ct, UserReferenceVersion.IsProjected(frozenDependencies)), frozenDependencies);
        var validation = await ValidateConfigurationAsync(current, ToJobPut(after, current.RowVersion), ct);
        if (validation.Status != OperationStatus.Success) throw new InvalidOperationException(validation.Error ?? "La configuración del proceso ya no es válida.");
        if (await _db.ScheduledJobs.AnyAsync(x => x.Id != current.Id && x.Code == after.Code, ct))
            throw new InvalidOperationException("El Código aprobado del proceso ya está ocupado.");
        var appliedReason = change.OperationReason;
        await ApplyJobConfigurationAsync(current, validation.Value!, update.Intent,
            OperationAuditReason.Reused(appliedReason), ct);
        await RequiredJobAudit().WriteOperationReasonAsync("ApplyScheduledJobConfiguration", nameof(ScheduledJob), current.PublicId,
            null, after, appliedReason.Reason, appliedReason.Context, ct);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db,
            await _db.ScheduledJobs.SingleAsync(x => x.Id == current.Id, ct),
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : JobOperations(update.Intent!, after), ct, change.JobId,
            beforeValues: change.Request is null ? null : JsonSerializer.Deserialize<JsonElement>(change.BeforeJson), request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            JobDefinition(await _db.ScheduledJobs.AsNoTracking().SingleAsync(x => x.Id == current.Id, ct)), JobModelJson);
    }

    private async Task ApplyJobConfigurationAsync(ScheduledJob current, ScheduledJob incoming, UpdateIntent? intent,
        OperationAuditReason auditReason, CancellationToken ct)
    {
        incoming.RowVersion = current.RowVersion; incoming.CreationPending = false;
        await new CrudService<ScheduledJob>(_db, RequiredJobAudit()).UpdateByInternalIdAsync(current.Id, incoming, ct, intent, auditReason);
    }
    private Task<bool> HasJobModelPendingAsync(long id, long? exceptId, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Id != exceptId
            && x.EntityType == nameof(ScheduledJob) && x.EntityId == id && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && JobModelPendingStatuses.Contains(x.Status), ct);
    private static IReadOnlyList<string> JobOperations(UpdateIntent intent, JobModelDefinition after)
        => ModelChangeOperations.ForChanges(intent.ChangedProperties.Any(x => x != "isEnabled"), false,
            intent.ChangedProperties.Contains("isEnabled"), after.IsEnabled ? "Active" : "Inactive");
    private async Task<string> JobDependenciesAsync(JobModelDefinition definition, CancellationToken ct, bool projected = true)
    {
        var recipients = await _db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => definition.NotificationRecipientUserIds.Contains(x.PublicId))
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var projectedUsers = recipients.Select(x => new { x.PublicId,
            Version = projected ? UserReferenceVersion.Capture(x) : Convert.ToBase64String(x.RowVersion), x.IsDeleted }).ToArray();
        var connectorId = definition.JobType == "ConnectorRead" ? ScheduledJobQueueRequestFactory.RequireConnectorId(definition.ParametersJson, definition.Code) : (Guid?)null;
        var connectors = await _db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == connectorId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted }).ToArrayAsync(ct);
        var reports = await _db.ReportDefinitions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => definition.JobType == "Report" && x.Code == definition.Code)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted }).ToArrayAsync(ct);
        var timeZone = await _db.SystemParameters.AsNoTracking().Where(x => x.Key == "SystemTimeZoneId")
            .Select(x => new { x.Key, x.Value }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { Recipients = projectedUsers, Connectors = connectors, Reports = reports, TimeZone = timeZone }, JobModelJson);
    }
    private SATAxis.Application.Abstractions.IAuditWriter RequiredJobAudit() => _audit ?? throw new InvalidOperationException("La auditoría del proceso no está disponible.");
    private static JobModelDefinition JobDefinition(ScheduledJob value) => new((value.Code ?? "").Trim(), (value.Name ?? "").Trim(), (value.JobType ?? "").Trim(), (value.ScheduleType ?? "").Trim(),
        (value.CronExpression ?? "").Trim(), (value.ParametersJson ?? "").Trim(), value.IsEnabled, value.NotificationRecipientUserIds.Order().ToArray());
    private static PutScheduledJobRequest ToJobPut(JobModelDefinition value, byte[] version, string? operationReason = null) => new()
    { Code = value.Code, Name = value.Name, JobType = value.JobType, ScheduleType = value.ScheduleType, CronExpression = value.CronExpression,
        ParametersJson = value.ParametersJson, IsEnabled = value.IsEnabled, NotificationRecipientUserIds = value.NotificationRecipientUserIds.ToList(),
        RowVersion = version, OperationReason = operationReason };
    private sealed record JobModelDefinition(string Code, string Name, string JobType, string ScheduleType, string CronExpression,
        string ParametersJson, bool IsEnabled, IReadOnlyList<Guid> NotificationRecipientUserIds);
}
