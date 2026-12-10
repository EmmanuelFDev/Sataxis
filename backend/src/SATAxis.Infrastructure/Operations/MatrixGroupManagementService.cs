using SATAxis.Application.Abstractions;
using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class MatrixGroupManagementService : IMatrixGroupManagementService
{
    private readonly SataxisDbContext _db;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly SATAxis.Application.Abstractions.IAuditWriter? _audit;

    public MatrixGroupManagementService(
        SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks,
        SATAxis.Application.Abstractions.IAuditWriter? audit = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _permissions = permissions;
        _tasks = tasks;
        _audit = audit;
    }

    public async Task<UseCaseResponse> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalMatrixGroupAsync(id, operationReason, key, cancellationToken);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new ModelChangePolicyScope(nameof(MatrixGroup), ExecutionOperationTypes.Delete)], false, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.MatrixGroupEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteAsync(id, null, null, cancellationToken, reason)
            : await PrepareGovernedDeleteAsync(id, cancellationToken, reason, requirements);
    }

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
        var internalId = await _db.MatrixGroups.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }

        var taskId = await PendingDeletionTaskIdAsync(internalId.Value, cancellationToken);
        return taskId.HasValue
            ? PendingDelete(id, taskId.Value, "El Grupo de Matrices tiene una eliminación pendiente y no puede modificarse.")
            : null;
    }

    public async Task DecorateDeletionStateAsync(
        IReadOnlyCollection<MatrixGroup> groups,
        CancellationToken cancellationToken = default
    )
    {
        var ids = groups.Where(x => !x.IsDeleted).Select(x => x.Id).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.MatrixGroupEntityType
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
        var taskByGroup = pending
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First().PublicId);

        foreach (var group in groups)
        {
            group.DeletionPending = taskByGroup.TryGetValue(group.Id, out var taskId);
            group.DeletionTaskId = group.DeletionPending ? taskId : null;
        }
    }

    internal async Task<UseCaseResponse> DeleteLocalMatrixGroupAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(MatrixGroup), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalMatrixGroupDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<MatrixGroup>(_db, request,
            () => ApplyDeleteAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedDeleteAsync(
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
            var group = await _db.MatrixGroups.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (group is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Grupo de Matrices.");
            }
            if (group.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = group.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(group.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(group.PublicId, pendingTaskId.Value, "El Grupo de Matrices ya tiene una eliminación pendiente.");
            }

            var blocked = await ValidateDeleteBlockersAsync(group, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = GroupSnapshot(group);
            var after = before with { IsDeleted = true };
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixGroup), group.Id, ct)) return UseCaseResponse.Conflict("La entidad tiene otro cambio pendiente.");
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(MatrixGroup), [ExecutionOperationTypes.Delete], ct);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, group, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.MatrixGroupEntityType,
                    group.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Grupo de Matrices",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion", RequiredResourcePermissionKeys: permissions),
                ct);
            if (submissionKey is null) await GovernedCatalogCommand.CaptureAsync(_db, group, prepared, ct);
            var task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la baja del Grupo de Matrices.");
            await RequiredAudit().WriteCapturedChangeAsync("RequestDelete", nameof(MatrixGroup), group.PublicId,
                before, after, context: new { TaskId = task.Id },
                justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteAsync(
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
            var group = publicId.HasValue
                ? await _db.MatrixGroups.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.MatrixGroups.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (group is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Grupo de Matrices.");
            }
            await _db.Entry(group).ReloadAsync(ct);
            var checkpoint = await GovernedCatalogCommand.ValidateDeletionAsync(_db, group, executionQueueItemId, JsonSerializer.Serialize(GroupSnapshot(group)), ct);
            var task = executionQueueItemId.HasValue
                ? await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                    ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking(), x => x.Id == executionQueueItemId.Value, ct) : null;
            var reasonContext = task is null ? (local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason.Context) : OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo.");
            var reason = task is null ? (local is null ? operationReason : ModelDefinitionApplication.FromRequest(local).OperationReason.Reason) : OperationReasonContextStorage.ReadReason(task.PayloadJson);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = group.PublicId, executionQueueItemId });
            if (local is null && !executionQueueItemId.HasValue && !group.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(MatrixGroup), group.Id, ct);
            if (!executionQueueItemId.HasValue && await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixGroup), group.Id, ct))
                return UseCaseResponse.Conflict("La entidad tiene un cambio pendiente.");
            if (group.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = group.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateDeleteBlockersAsync(group, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = GroupSnapshot(group);
            LocalCatalogDeletion.Require(local, group, before, before with { IsDeleted = true });
            group.IsDeleted = true;
            await _db.SaveChangesAsync(ct);

            var after = new { snapshot = GroupSnapshot(group), executionQueueItemId };
            if (reasonContext is null)
                await RequiredAudit().WriteCapturedOperationReasonAsync("Delete", nameof(MatrixGroup), group.PublicId,
                    oldValues: before, newValues: after, justification: reason ?? string.Empty, cancellationToken: ct,
                    module: "IAM", category: "Matrices",
                    message: "Se eliminó lógicamente el Grupo de Matrices sin modificar matrices ni importaciones históricas.");
            else
                await RequiredAudit().WriteOperationReasonAsync("Delete", nameof(MatrixGroup), group.PublicId,
                    before, after, reason ?? string.Empty, reasonContext, ct, module: "IAM", category: "Matrices",
                    message: "Se eliminó lógicamente el Grupo de Matrices sin modificar matrices ni importaciones históricas.");

            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, group, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = group.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateDeleteBlockersAsync(
        MatrixGroup group,
        CancellationToken cancellationToken
    )
    {
        var matrixCount = await _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted && x.MatrixGroupId == group.Id, cancellationToken);
        var terminalStatuses = new[]
        {
            MatrixImportStatuses.Committed,
            MatrixImportStatuses.Cancelled,
            MatrixImportStatuses.Failed
        };
        var openImportCount = await _db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.MatrixGroupId == group.Id
                             && !terminalStatuses.Contains(x.Status), cancellationToken);
        if (matrixCount == 0 && openImportCount == 0)
        {
            return null;
        }

        var blockers = new List<object>();
        if (matrixCount > 0)
        {
            blockers.Add(new { entity = nameof(SecurityMatrix), field = nameof(SecurityMatrix.MatrixGroupId), count = matrixCount });
        }
        if (openImportCount > 0)
        {
            blockers.Add(new { entity = nameof(MatrixImportBatch), field = nameof(MatrixImportBatch.MatrixGroupId), count = openImportCount });
        }
        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "matrix-group-in-use",
            entity = ModelActionExecutionPolicies.MatrixGroupEntityType,
            blockers,
            message = "El Grupo de Matrices está usado por matrices no eliminadas o importaciones abiertas. Elimine las matrices o finalice las importaciones antes de eliminar el grupo."
        });
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        long groupId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.MatrixGroupEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == groupId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static UseCaseResponse PendingDelete(
        Guid id,
        Guid taskId,
        string message
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.MatrixGroupEntityType,
            id,
            deletionTaskId = taskId,
            message
        });
    }

    private async Task<string> BuildUniqueCodeAsync(
        string name,
        long? currentId,
        CancellationToken cancellationToken
    )
    {
        var baseCode = BuildCode(name);
        var candidate = baseCode;
        var suffix = 2;
        while (await _db.MatrixGroups.IgnoreQueryFilters().AnyAsync(x => x.Code == candidate && x.Id != currentId, cancellationToken))
        {
            var maxBaseLength = Math.Max(1, 60 - suffix.ToString(CultureInfo.InvariantCulture).Length - 1);
            candidate = $"{baseCode[..Math.Min(baseCode.Length, maxBaseLength)]}-{suffix}";
            suffix++;
        }
        return candidate;
    }

    private static string BuildCode(
        string value
    )
    {
        var normalized = value.Normalize(System.Text.NormalizationForm.FormD).ToUpperInvariant();
        var chars = normalized.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).Select(ch => char.IsLetterOrDigit(ch) ? ch : '-');
        var cleaned = string.Join('-', new string(chars.ToArray()).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return cleaned.Length == 0 ? $"GRUPO-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}" : cleaned[..Math.Min(cleaned.Length, 60)];
    }

    private static string Normalize(
        string? value
    )
    {
        return (value ?? string.Empty).Trim();
    }
    private static MatrixGroupSnapshot GroupSnapshot(
        MatrixGroup group
    )
    {
        return new(group.PublicId, group.Code, group.Name, group.Description, group.SortOrder, group.IsDeleted);
    }
    private static object AuditPayload(
        MatrixGroup group
    )
    {
        return GroupSnapshot(group);
    }

    private sealed record MatrixGroupSnapshot(
        Guid Id,
        string Code,
        string Name,
        string Description,
        int SortOrder,
        bool IsDeleted
    );
}
