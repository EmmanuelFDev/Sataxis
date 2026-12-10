using SATAxis.Application.Auth;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly JsonSerializerOptions DefinitionJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] DefinitionSaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];
    private static readonly string[] DefinitionPendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    public Task<UseCaseResponse> CreateDefinitionAsync(CreateReportDefinitionRequest request, CancellationToken cancellationToken = default)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        return LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(null, request.ToPutRequest(), key, cancellationToken)
            : SaveReportDefinitionAsync(null, request.ToPutRequest(), cancellationToken);
    }
    public Task<UseCaseResponse> SaveDefinitionAsync(Guid id, PutReportDefinitionRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, request, key, cancellationToken)
            : SaveReportDefinitionAsync(id, request, cancellationToken);

    internal async Task<UseCaseResponse> SaveLocalDefinitionAsync(Guid? id, PutReportDefinitionRequest request, Guid key, CancellationToken ct)
    {
        var result = await SaveReportDefinitionAsync(id, request, ct, key);
        if (result.Value is not ReportDefinitionResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task } resource)
            return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, RequireLifecycleTasks(), task, ApplyLocalDefinitionAsync, ct);
        var current = await _db.ReportDefinitions.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.PublicId == resource.Id && !x.IsDeleted, ct);
        var response = (await ToDefinitionResponseAsync(current, ct)) with { GovernedTask = applied };
        return id.HasValue ? UseCaseResponse.Ok(response) : UseCaseResponse.Created(response);
    }

    private Task<UseCaseResponse> SaveReportDefinitionAsync(Guid? id, PutReportDefinitionRequest request, CancellationToken cancellationToken, Guid? submissionKey = null)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var current = id.HasValue ? await _db.ReportDefinitions.SingleOrDefaultAsync(x => x.PublicId == id, ct) : null;
            if (current is not null) await _db.Entry(current).ReloadAsync(ct);
            if (id.HasValue && (current is null || current.IsDeleted)) return UseCaseResponse.NotFound("No se encontró la Definición de Reporte.");
            if (current is not null)
            {
                UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
                if (await HasDefinitionPendingAsync(current.Id, null, ct)) return UseCaseResponse.Conflict("La Definición de Reporte tiene una propuesta pendiente.");
            }
            var after = ReportModel(request.ToEntity());
            var before = current is null ? null : ReportModel(current);
            await ValidateDefinitionModelAsync(current, after, ct);
            var draft = current is null || current.CreationPending;
            var intent = draft ? null : PartialUpdateContract<PutReportDefinitionRequest>.Describe(DefinitionPut(before!, current!.RowVersion),
                DefinitionPut(after, current!.RowVersion), DefinitionJson, request.RequestedProperties);
            IReadOnlyList<string> operations = draft ? [ExecutionOperationTypes.Create] : DefinitionOperations(intent!, after);
            if (operations.Count == 0) return UseCaseResponse.Ok(await ToDefinitionResponseAsync(current!, ct));
            var permissionOperations = draft && after.IsActive ? operations.Append(ExecutionOperationTypes.Activate) : operations;
            var evaluator = _reportActor is null ? null : new ResourcePermissionEvaluator(_db, _reportActor);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(evaluator, nameof(ReportDefinition), permissionOperations, ct);
            if (current is not null) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(ReportDefinition), current.Id, ct, intent);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(ReportDefinition), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonRequirements.EffectiveMode);
            var immediate = submissionKey is null;
            foreach (var operation in operations)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(ReportDefinition), operation, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            var incoming = DefinitionPut(after, current?.RowVersion ?? new byte[8]).ToEntity();
            if (current is null)
            {
                incoming.IsActive = immediate && after.IsActive; incoming.CreationPending = !immediate;
                _db.ReportDefinitions.Add(incoming); await _db.SaveChangesAsync(ct); current = incoming;
                await DefinitionAudit().WriteCapturedOperationReasonAsync("Create", nameof(ReportDefinition), current.PublicId,
                    newValues: ReportModel(current), justification: reason ?? string.Empty,
                    required: reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                if (immediate)
                {
                    await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, operations, ct);
                    return UseCaseResponse.Created(await ToDefinitionResponseAsync(current, ct));
                }
            }
            else if (immediate)
            {
                incoming.RowVersion = current.RowVersion;
                var saved = await new CrudService<ReportDefinition>(_db, DefinitionAudit()).UpdateByInternalIdAsync(current.Id, incoming, ct, intent,
                    OperationAuditReason.Captured(reason, reasonRequirements.EffectiveMode == OperationReasonMode.Required))
                    ?? throw new InvalidOperationException("La Definición de Reporte ya no está disponible.");
                await DefinitionAudit().WriteCapturedOperationReasonAsync("UpdateReportDefinition", nameof(ReportDefinition), saved.PublicId,
                    before, after, reason ?? string.Empty, reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct);
                await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, saved, operations, ct, beforeValues: before, afterValues: after);
                return UseCaseResponse.Ok(await ToDefinitionResponseAsync(saved, ct));
            }
            var command = new PrepareEntityAccessChangeTaskRequest(nameof(ReportDefinition), current.Id,
                ExecutionQueueTypes.OperationalCatalogLifecycle, operations[0], $"Guardar Definición de Reporte {after.Name}",
                reason, draft ? "{}" : JsonSerializer.Serialize(before, DefinitionJson),
                JsonSerializer.Serialize(after, DefinitionJson), [], OperationVariant: "CatalogDefinition", UpdateIntent: intent,
                BaseRowVersion: draft ? null : Convert.ToBase64String(current.RowVersion), OperationTypes: operations, RequiredResourcePermissionKeys: requiredPermissions);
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
                await GovernedCommandApplicationCheckpoint.CaptureAsync<ReportDefinition>(_db, taskId, current.Id, ct);
            }
            await DefinitionAudit().WriteCapturedChangeAsync("RequestReportDefinitionChange", nameof(ReportDefinition), current.PublicId,
                before: draft ? null : before, after, context: new { TaskId = task.Id },
                justification: reason ?? string.Empty, required: reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se registró la definición completa del Reporte; se conserva la definición vigente hasta su aplicación.");
            var response = (await ToDefinitionResponseAsync(current, ct)) with { GovernedTask = task };
            return id.HasValue ? UseCaseResponse.Ok(response) : UseCaseResponse.Created(response);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(ReportDefinition), task.EntityId ?? 0,
                ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, DefinitionSaveOperations, ct);
            if (checkpoint.Applied) return;
            await ApplySavedDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplySavedDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, ct);

    private async Task<string> ApplySavedDefinitionAsync(ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(ReportDefinition)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !DefinitionSaveOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.ReportDefinitions.SingleAsync(x => x.Id == change.EntityId, ct);
        await _db.Entry(current).ReloadAsync(ct);
        var effectiveBefore = ReportModel(current);
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var update = GovernedModelUpdateIntent.Require<PutReportDefinitionRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        var after = JsonSerializer.Deserialize<ReportModelDefinition>(change.AfterJson, DefinitionJson)
            ?? throw new InvalidOperationException("La tarea no conserva la Definición de Reporte aprobada.");
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending || current.IsActive) throw new InvalidOperationException("El alta del Reporte no conserva su borrador inerte.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            change.RequireBaseVersion(update.Version);
            if (delta)
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, after, effectiveBefore,
                    update.Intent!, DefinitionJson, nameof(ReportDefinition));
            else GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(effectiveBefore, DefinitionJson), change.BeforeJson);
            change.RequireOperations(payload.RootElement, DefinitionOperations(update.Intent!, after));
        }
        if (await HasDefinitionPendingAsync(current.Id, change.JobId, ct)) throw new InvalidOperationException("El Reporte tiene otra propuesta de definición pendiente.");
        await ValidateDefinitionModelAsync(current, after, ct);
        var incoming = DefinitionPut(after, current.RowVersion).ToEntity(); incoming.RowVersion = current.RowVersion;
        var inheritedReason = change.OperationReason;
        await new CrudService<ReportDefinition>(_db, DefinitionAudit()).UpdateByInternalIdAsync(current.Id, incoming, ct, update.Intent,
            OperationAuditReason.Reused(inheritedReason));
        await DefinitionAudit().WriteOperationReasonAsync("ApplyReportDefinitionChange", nameof(ReportDefinition), current.PublicId,
            delta ? JsonSerializer.Serialize(effectiveBefore, DefinitionJson) : change.BeforeJson, after, inheritedReason.Reason, inheritedReason.Context, ct,
            module: "IAM", category: "Reportes", message: "Se aplicó la definición aprobada del Reporte.");
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db,
            await _db.ReportDefinitions.SingleAsync(x => x.Id == current.Id, ct),
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : DefinitionOperations(update.Intent!, after), ct, change.JobId,
            beforeValues: change.Request is null ? null : delta ? JsonSerializer.SerializeToElement(effectiveBefore, DefinitionJson) : JsonSerializer.Deserialize<JsonElement>(change.BeforeJson), request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            ReportModel(await _db.ReportDefinitions.AsNoTracking().SingleAsync(x => x.Id == current.Id, ct)), DefinitionJson);
    }

    private async Task ValidateDefinitionModelAsync(ReportDefinition? current, ReportModelDefinition after, CancellationToken ct)
    {
        var request = DefinitionPut(after, current?.RowVersion ?? new byte[8]);
        Validator.ValidateObject(request, new ValidationContext(request), true);
        if (await _db.ReportDefinitions.IgnoreQueryFilters().AnyAsync(x => (current == null || x.Id != current.Id) && x.Code == after.Code, ct))
            throw new InvalidOperationException("Ya existe una Definición de Reporte con ese Código.");
        if (current is not null && current.Code != after.Code
            && await _db.ScheduledJobs.AnyAsync(x => x.JobType == "Report" && x.Code == current.Code, ct))
            throw new InvalidOperationException("No se puede cambiar el Código de un Reporte utilizado por un proceso programado. Resuelva primero esa referencia.");
    }
    private Task<bool> HasDefinitionPendingAsync(long id, long? exceptId, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Id != exceptId
            && x.EntityType == nameof(ReportDefinition) && x.EntityId == id && DefinitionPendingStatuses.Contains(x.Status), ct);
    private static IReadOnlyList<string> DefinitionOperations(UpdateIntent intent, ReportModelDefinition after)
        => ModelChangeOperations.ForChanges(intent.ChangedProperties.Any(x => x != "isActive"), false,
            intent.ChangedProperties.Contains("isActive"), after.IsActive ? "Active" : "Inactive");
    private IAuditWriter DefinitionAudit() => _audit ?? throw new InvalidOperationException("La auditoría de Definiciones de Reporte no está disponible.");
    private static ReportModelDefinition ReportModel(ReportDefinition value) => new((value.Code ?? "").Trim(), (value.Name ?? "").Trim(), (value.Description ?? "").Trim(),
        (value.Category ?? "").Trim(), (value.DefaultFormat ?? "").Trim().ToUpperInvariant(), (value.QueryType ?? "").Trim(), value.IsActive);
    private static PutReportDefinitionRequest DefinitionPut(ReportModelDefinition value, byte[] version) => new()
    { Code = value.Code, Name = value.Name, Description = value.Description, Category = value.Category, DefaultFormat = value.DefaultFormat,
        QueryType = value.QueryType, IsActive = value.IsActive, RowVersion = version };
    private sealed record ReportModelDefinition(string Code, string Name, string Description, string Category, string DefaultFormat, string QueryType, bool IsActive);
}
