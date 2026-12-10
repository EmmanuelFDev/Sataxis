using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class MatrixTemplateApplicationService : IMatrixTemplateApplicationService
{
    private readonly SataxisDbContext _db;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly IMatrixPublicBoundaryService _boundary;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly SATAxis.Application.Abstractions.IAuditWriter? _audit;

    public MatrixTemplateApplicationService(
        SataxisDbContext db,
        IMatrixPublicBoundaryService boundary,
        IAccessChangeTaskApplicationService tasks,
        SATAxis.Application.Abstractions.IAuditWriter? audit = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _permissions = permissions;
        _boundary = boundary;
        _tasks = tasks;
        _audit = audit;
    }

    public async Task<OperationResult<IReadOnlyList<MatrixTemplateFieldResponse>>> GetFieldsAsync(
        Guid templateId,
        CancellationToken cancellationToken = default
    )
    {
        var template = await _db.MatrixTemplates.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == templateId, cancellationToken);
        if (template is null)
        {
            return OperationResult<IReadOnlyList<MatrixTemplateFieldResponse>>.NotFound();
        }
        var rows = await _db.MatrixTemplateFields.Where(x => x.MatrixTemplateId == template.Id).OrderBy(x => x.SortOrder).ToListAsync(cancellationToken);
        return OperationResult<IReadOnlyList<MatrixTemplateFieldResponse>>.Success(await _boundary.ToTemplateFieldResponsesAsync(rows, cancellationToken));
    }

    public async Task<UseCaseResponse> DeleteTemplateAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalMatrixTemplateAsync(id, operationReason, key, cancellationToken);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new ModelChangePolicyScope(nameof(MatrixTemplate), ExecutionOperationTypes.Delete)], false, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.MatrixTemplateEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteTemplateAsync(id, null, null, cancellationToken, reason)
            : await PrepareGovernedTemplateDeleteAsync(id, cancellationToken, reason, requirements);
    }

    public Task<UseCaseResponse> ApplyDeleteTemplateByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteTemplateAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateTemplateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.MatrixTemplates.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }

        var taskId = await PendingTemplateDeletionTaskIdAsync(internalId.Value, cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = ModelActionExecutionPolicies.MatrixTemplateEntityType,
                deletionTaskId = taskId,
                message = "La Plantilla de Matriz tiene una eliminación pendiente y no puede modificarse."
            })
            : null;
    }

    public async Task DecorateTemplateDeletionStateAsync(
        IReadOnlyCollection<MatrixTemplate> templates,
        CancellationToken cancellationToken = default
    )
    {
        var ids = templates.Where(x => !x.IsDeleted).Select(x => x.Id).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.MatrixTemplateEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId.HasValue
                        && ids.Contains(x.EntityId.Value)
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
            .ToListAsync(cancellationToken);
        var taskByTemplate = pending
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First().PublicId);

        foreach (var template in templates)
        {
            template.DeletionPending = taskByTemplate.TryGetValue(template.Id, out var taskId);
            template.DeletionTaskId = template.DeletionPending ? taskId : null;
        }
    }

    internal async Task<UseCaseResponse> DeleteLocalMatrixTemplateAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(MatrixTemplate), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedTemplateDeleteAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalMatrixTemplateDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<MatrixTemplate>(_db, request,
            () => ApplyDeleteTemplateAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedTemplateDeleteAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? reason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var template = await _db.MatrixTemplates.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (template is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Plantilla de Matriz.");
            }
            if (template.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = template.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingTemplateDeletionTaskIdAsync(template.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingTemplateDelete(template.PublicId, pendingTaskId.Value);
            }

            var blocked = await ValidateTemplateDeleteBlockersAsync(template, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var fieldCount = await _db.MatrixTemplateFields.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => !x.IsDeleted && x.MatrixTemplateId == template.Id, ct);
            var before = TemplateSnapshot(template, fieldCount);
            var after = before with { IsDeleted = true, DeletedFieldCount = fieldCount };
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixTemplate), template.Id, ct)) return UseCaseResponse.Conflict("La entidad tiene otro cambio pendiente.");
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(MatrixTemplate), [ExecutionOperationTypes.Delete], ct);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, template, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.MatrixTemplateEntityType,
                    template.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Plantilla de Matriz",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion", RequiredResourcePermissionKeys: permissions),
                ct);
            if (submissionKey is null) await GovernedCatalogCommand.CaptureAsync(_db, template, prepared, ct);
            var task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la baja de la Plantilla.");
            await RequiredAudit().WriteCapturedChangeAsync("RequestDelete", nameof(MatrixTemplate), template.PublicId,
                before, after, context: new { TaskId = task.Id },
                justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteTemplateAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var template = publicId.HasValue
                ? await _db.MatrixTemplates.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.MatrixTemplates.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (template is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Plantilla de Matriz.");
            }
            await _db.Entry(template).ReloadAsync(ct);
            var checkpoint = await GovernedCatalogCommand.ValidateDeletionAsync(_db, template, executionQueueItemId, JsonSerializer.Serialize(TemplateSnapshot(template, await _db.MatrixTemplateFields.CountAsync(x => x.MatrixTemplateId == template.Id && !x.IsDeleted, ct))), ct);
            var task = executionQueueItemId.HasValue
                ? await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                    ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking(), x => x.Id == executionQueueItemId.Value, ct) : null;
            var reasonContext = task is null ? (local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason.Context) : OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo.");
            var reason = task is null ? (local is null ? operationReason : ModelDefinitionApplication.FromRequest(local).OperationReason.Reason) : OperationReasonContextStorage.ReadReason(task.PayloadJson);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = template.PublicId, executionQueueItemId });
            if (local is null && !executionQueueItemId.HasValue && !template.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(MatrixTemplate), template.Id, ct);
            if (!executionQueueItemId.HasValue && await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixTemplate), template.Id, ct))
                return UseCaseResponse.Conflict("La entidad tiene un cambio pendiente.");
            if (template.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = template.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateTemplateDeleteBlockersAsync(template, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var fields = await _db.MatrixTemplateFields.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.MatrixTemplateId == template.Id)
                .ToListAsync(ct);
            var before = TemplateSnapshot(template, fields.Count);
            LocalCatalogDeletion.Require(local, template, before, before with { IsDeleted = true, DeletedFieldCount = fields.Count });
            foreach (var field in fields)
            {
                field.IsDeleted = true;
            }
            template.IsDeleted = true;
            await _db.SaveChangesAsync(ct);

            var after = new { snapshot = TemplateSnapshot(template, fields.Count), executionQueueItemId };
            var message = $"Se eliminó lógicamente la Plantilla de Matriz y sus {fields.Count} campos sin modificar los lotes históricos.";
            if (reasonContext is null)
                await RequiredAudit().WriteCapturedOperationReasonAsync("Delete", nameof(MatrixTemplate), template.PublicId,
                    oldValues: before, newValues: after, justification: reason ?? string.Empty, cancellationToken: ct,
                    module: "IAM", category: "Matrices", message: message);
            else
                await RequiredAudit().WriteOperationReasonAsync("Delete", nameof(MatrixTemplate), template.PublicId,
                    before, after, reason ?? string.Empty, reasonContext, ct, module: "IAM", category: "Matrices", message: message);

            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, template, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = template.PublicId, deletedFieldCount = fields.Count, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateTemplateDeleteBlockersAsync(
        MatrixTemplate template,
        CancellationToken cancellationToken
    )
    {
        var terminalStatuses = new[]
        {
            MatrixImportStatuses.Committed,
            MatrixImportStatuses.Cancelled,
            MatrixImportStatuses.Failed
        };
        var openBatchCount = await _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.TemplateId == template.Id
                             && !terminalStatuses.Contains(x.Status), cancellationToken);
        if (openBatchCount == 0)
        {
            return null;
        }

        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "matrix-template-has-open-imports",
            entity = ModelActionExecutionPolicies.MatrixTemplateEntityType,
            blockers = new[]
            {
                new { entity = nameof(MatrixImportBatch), field = nameof(MatrixImportBatch.TemplateId), count = openBatchCount }
            },
            message = "La Plantilla de Matriz tiene importaciones abiertas. Confirme, cancele o finalice esos lotes antes de eliminarla."
        });
    }

    private async Task<Guid?> PendingTemplateDeletionTaskIdAsync(
        long templateId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.MatrixTemplateEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == templateId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static UseCaseResponse PendingTemplateDelete(
        Guid id,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.MatrixTemplateEntityType,
            id,
            deletionTaskId = taskId,
            message = "La Plantilla de Matriz ya tiene una eliminación pendiente."
        });
    }

    private static MatrixTemplateSnapshot TemplateSnapshot(
        MatrixTemplate template,
        int fieldCount
    )
    {
        return new(
            template.PublicId,
            template.Code,
            template.Name,
            template.MatrixType,
            template.TechnicalPlatformId,
            template.BusinessApplicationId,
            template.IsDeleted,
            fieldCount,
            template.IsDeleted ? fieldCount : 0);
    }

    private sealed record MatrixTemplateSnapshot(
        Guid Id,
        string Code,
        string Name,
        string MatrixType,
        long? TechnicalPlatformId,
        long? BusinessApplicationId,
        bool IsDeleted,
        int FieldCount,
        int DeletedFieldCount
    );
}
