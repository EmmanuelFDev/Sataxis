using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SoDRuleLifecycleService : ISoDRuleLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAuditWriter? _audit;
    private readonly IResourcePermissionEvaluator? _permissions;

    public SoDRuleLifecycleService(
        SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter? audit = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _tasks = tasks;
        _audit = audit;
        _permissions = permissions;
    }

    public async Task<UseCaseResponse> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalSoDRuleAsync(id, operationReason, key, cancellationToken);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.SoDRuleEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(SoDRule), ExecutionOperationTypes.Delete)], false, cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteAsync(id, null, null, cancellationToken, operationReason, requirements)
            : await PrepareGovernedDeleteAsync(id, cancellationToken, operationReason, requirements);
    }

    public Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    ) => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<SoDRule>(
        _db,
        ModelActionExecutionPolicies.SoDRuleEntityType,
        cancellationToken);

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
        var ruleId = await _db.SoDRules.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!ruleId.HasValue)
        {
            return null;
        }

        var taskId = await PendingDeletionTaskIdAsync(ruleId.Value, cancellationToken);
        return taskId.HasValue
            ? PendingDelete(id, taskId.Value, "La regla SoD tiene una eliminación pendiente y no puede modificarse.")
            : null;
    }

    internal async Task<UseCaseResponse> DeleteLocalSoDRuleAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(SoDRule), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalSoDRuleDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<SoDRule>(_db, request,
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
            var rule = await _db.SoDRules.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (rule is null)
            {
                return UseCaseResponse.NotFound("No se encontró la regla SoD.");
            }
            if (rule.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = rule.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(rule.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(rule.PublicId, pendingTaskId.Value, "La regla SoD ya tiene una eliminación pendiente.");
            }

            var before = Snapshot(rule, false);
            var after = before with { IsDeleted = true };
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(SoDRule), rule.Id, ct)) return UseCaseResponse.Conflict("La entidad tiene otro cambio pendiente.");
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SoDRule), [ExecutionOperationTypes.Delete], ct);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, rule, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SoDRuleEntityType,
                    rule.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    $"Eliminar regla SoD '{rule.Name}'",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion", RequiredResourcePermissionKeys: permissions),
                ct);
            if (submissionKey is null) await GovernedCatalogCommand.CaptureAsync(_db, rule, prepared, ct);
            if ((int)prepared.Status < 400 && _audit is not null)
                await _audit.WriteCapturedOperationReasonAsync("RequestSoDRuleDeletion", nameof(SoDRule), rule.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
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
            var rule = publicId.HasValue
                ? await _db.SoDRules.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.SoDRules.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (rule is null)
            {
                return UseCaseResponse.NotFound("No se encontró la regla SoD.");
            }
            await _db.Entry(rule).ReloadAsync(ct);
            var checkpoint = await GovernedCatalogCommand.ValidateDeletionAsync(_db, rule, executionQueueItemId, JsonSerializer.Serialize(Snapshot(rule, false)), ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = rule.PublicId, executionQueueItemId });
            if (local is null && !executionQueueItemId.HasValue && !rule.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SoDRule), rule.Id, ct);
            if (!executionQueueItemId.HasValue && await GovernedCatalogCommand.PendingAsync(_db, nameof(SoDRule), rule.Id, ct))
                return UseCaseResponse.Conflict("La entidad tiene un cambio pendiente.");
            if (rule.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = rule.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (local is null && !executionQueueItemId.HasValue)
            {
                var pendingTaskId = await PendingDeletionTaskIdAsync(rule.Id, ct);
                if (pendingTaskId.HasValue)
                {
                    return PendingDelete(rule.PublicId, pendingTaskId.Value, "La regla SoD ya tiene una eliminación pendiente.");
                }
            }

            var before = Snapshot(rule, false);
            LocalCatalogDeletion.Require(local, rule, before, before with { IsDeleted = true });
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var deletedAt = DateTimeOffset.UtcNow;
            rule.IsDeleted = true;
            rule.DeletedAt = deletedAt;
            rule.UpdatedAt = deletedAt;
            await _db.SaveChangesAsync(ct);

            if (_audit is not null)
            {
                if (local is not null)
                {
                    var inherited = ModelDefinitionApplication.FromRequest(local).OperationReason;
                    await _audit.WriteOperationReasonAsync("Delete", nameof(SoDRule), rule.PublicId,
                        before, new { snapshot = Snapshot(rule, true), executionQueueItemId }, inherited.Reason, inherited.Context, ct,
                        module: "IAM", category: "Riesgo", message: "Se eliminó lógicamente la regla SoD.");
                }
                else if (executionQueueItemId.HasValue)
                {
                    var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                        .Where(item => item.Id == executionQueueItemId.Value)
                        .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
                    var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                        ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de la baja de la regla SoD.");
                    await _audit.WriteOperationReasonAsync("Delete", nameof(SoDRule), rule.PublicId,
                        before, new { snapshot = Snapshot(rule, true), executionQueueItemId },
                        appliedReason.Reason, appliedReason.Context, ct,
                        module: "IAM", category: "Riesgo", message: "Se eliminó lógicamente la regla SoD.");
                }
                else
                {
                    await _audit.WriteCapturedOperationReasonAsync("Delete", nameof(SoDRule), rule.PublicId,
                        before, new { snapshot = Snapshot(rule, true), executionQueueItemId },
                        operationReason ?? string.Empty, requirements?.EffectiveMode == OperationReasonMode.Required, ct,
                        module: "IAM", category: "Riesgo",
                        message: "Se eliminó lógicamente la regla SoD sin modificar sus datos ni las violaciones históricas relacionadas.");
                }
                if (requirements is not null)
                    await _audit.WriteCapturedOperationReasonAsync("DeleteSoDRule", nameof(SoDRule), rule.PublicId,
                        before, Snapshot(rule, true), operationReason ?? string.Empty,
                        requirements.EffectiveMode == OperationReasonMode.Required, ct);
            }

            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, rule, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, rule, ct), ct), request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = rule.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        long ruleId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.SoDRuleEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == ruleId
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
            code = "entity-deletion-pending",
            entity = ModelActionExecutionPolicies.SoDRuleEntityType,
            id,
            deletionTaskId = taskId,
            message
        });
    }

    private static SoDRuleSnapshot Snapshot(
        SoDRule rule,
        bool isDeleted
    )
    {
        return new(
            rule.PublicId,
            rule.Code,
            rule.Name,
            rule.Description,
            rule.TechnicalPlatformId,
            rule.BusinessApplicationId,
            rule.FirstTechnicalRoleId,
            rule.SecondTechnicalRoleId,
            rule.FirstTechnicalPermissionId,
            rule.SecondTechnicalPermissionId,
            rule.IncompatibilityType,
            rule.DefinitionSource,
            rule.SuggestedBySecurityMatrixVersionId,
            rule.Severity,
            rule.RequiresAccessException,
            rule.ValidFrom,
            rule.ValidTo,
            rule.Status,
            isDeleted);
    }

    private sealed record SoDRuleSnapshot(
        Guid Id,
        string Code,
        string Name,
        string Description,
        long? TechnicalPlatformId,
        long? BusinessApplicationId,
        long? FirstTechnicalRoleId,
        long? SecondTechnicalRoleId,
        long? FirstTechnicalPermissionId,
        long? SecondTechnicalPermissionId,
        string IncompatibilityType,
        string DefinitionSource,
        long? SuggestedBySecurityMatrixVersionId,
        string Severity,
        bool RequiresAccessException,
        DateTimeOffset? ValidFrom,
        DateTimeOffset? ValidTo,
        string Status,
        bool IsDeleted
    );
}
