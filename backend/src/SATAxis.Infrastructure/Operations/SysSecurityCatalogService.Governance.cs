using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    private static readonly JsonSerializerOptions SecurityJson = new(JsonSerializerDefaults.Web);
    private Task<OperationAuditReason> CaptureSecurityReasonAsync(string entityType,
        IReadOnlyList<string> operations, string? requestedReason, CancellationToken ct)
        => SecurityOperationAudit.CaptureAsync(SecurityDb, entityType, operations, requestedReason, ct);

    private Task WriteSecurityAuditAsync(string action, string entityType, Guid publicId,
        object? before, object? after, OperationAuditReason reason, CancellationToken ct)
        => SecurityOperationAudit.WriteAsync(_audit, action, entityType, publicId, before, after, reason, ct);
    private static readonly string[] SecuritySaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate,
        ExecutionOperationTypes.UpdateSystemRoles, ExecutionOperationTypes.UpdateSystemPermissions,
        ExecutionOperationTypes.UpdateSystemAssignments, ExecutionOperationTypes.UpdateSystemGroups];
    private SataxisDbContext SecurityDb => (_data as EfApplicationDataSession)?.Context
        ?? throw new InvalidOperationException("El gobierno de seguridad requiere la sesión de persistencia del sistema.");

    private async Task WriteSecurityDeletionAuditAsync<TSnapshot, TContext>(string entityType, Guid publicId,
        TSnapshot before, TSnapshot after, TContext auditContext,
        long? taskId, string? reason, OperationReasonRequirements? requirements, CancellationToken ct, ModelChangeRequest? local = null)
        where TSnapshot : class
        where TContext : notnull
    {
        if (local is not null)
        {
            var inherited = ModelDefinitionApplication.FromRequest(local).OperationReason;
            await _audit.WriteOperationChangeAsync("Delete", entityType, publicId, before, after, auditContext,
                inherited.Reason, inherited.Context, ct, module: "Seguridad interna", category: "Autorización");
            return;
        }
        if (requirements is not null)
        {
            await _audit.WriteCapturedChangeAsync("Delete", entityType, publicId, before, after, auditContext,
                reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct,
                module: "Seguridad interna", category: "Autorización");
            return;
        }
        if (taskId.HasValue)
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.Id == taskId.Value)
                .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
            var context = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId);
            if (context is not null)
            {
                using var payload = JsonDocument.Parse(task.PayloadJson);
                var captured = payload.RootElement.TryGetProperty("reason", out var saved) && saved.ValueKind == JsonValueKind.String
                    ? saved.GetString() ?? string.Empty : string.Empty;
                await _audit.WriteOperationChangeAsync("Delete", entityType, publicId, before, after, auditContext,
                    captured, context, ct, module: "Seguridad interna", category: "Autorización");
                return;
            }
            throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de la baja de seguridad.");
        }
        await _audit.WriteChangeAsync("Delete", entityType, publicId, before, after, auditContext, cancellationToken: ct,
            module: "Seguridad interna", category: "Autorización");
    }

    private async Task<OperationResult<T>> SecurityTransactionAsync<T>(Func<CancellationToken, Task<OperationResult<T>>> apply, CancellationToken ct)
    {
        try
        {
            return await _data.ExecuteTransactionAsync(async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, token);
                return await apply(token);
            }, ct, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return OperationResult<T>.Validation(error.Message); }
        catch (ResourceVersionConflictException error) { return OperationResult<T>.Conflict(error.Message); }
        catch (DbUpdateConcurrencyException) { return OperationResult<T>.Conflict("El registro cambió. Recargue los datos antes de guardar."); }
    }

    private Task<bool> HasSecurityChangeAsync(string entityType, long entityId, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).BlockingModelOperations().AsNoTracking().AnyAsync(x => !x.IsDeleted
            && x.EntityType == entityType && x.EntityId == entityId
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Running
                || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Failed), ct);

    private async Task<bool> RequiresSecurityGovernanceAsync(string entityType, IReadOnlyList<string> operations, CancellationToken ct)
    {
        var governed = false;
        foreach (var operation in operations)
            governed |= (await ActionGovernancePolicyResolver.ResolveAsync(SecurityDb, entityType, operation, ct)).ExecutionMode != ActionExecutionModes.Immediate;
        return governed;
    }

    private async Task<AccessChangeTaskDto> PrepareSecurityAsync<TEntity, TDefinition>(TEntity entity, TDefinition? before,
        TDefinition after, UpdateIntent? intent, IReadOnlyList<string> operations, string dependencies, string? operationReason, CancellationToken ct,
        Guid? localSubmissionKey = null, IReadOnlyList<string>? requiredPermissions = null)
        where TEntity : PublicEntity where TDefinition : class
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(SecurityDb,
            operations.Select(operation => new ModelChangePolicyScope(typeof(TEntity).Name, operation)).ToArray(), false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var command = new PrepareEntityAccessChangeTaskRequest(typeof(TEntity).Name, entity.Id, ExecutionQueueTypes.OperationalCatalogLifecycle,
            operations[0], "Guardar definición de seguridad", reason,
            before is null ? "{}" : JsonSerializer.Serialize(before, SecurityJson), JsonSerializer.Serialize(after, SecurityJson), [],
            OperationVariant: "SecurityDefinition", ModelDefinitionJson: dependencies, UpdateIntent: intent,
            BaseRowVersion: before is null ? null : Convert.ToBase64String(entity.RowVersion), OperationTypes: operations,
            RequiredResourcePermissionKeys: requiredPermissions);
        AccessChangeTaskDto task;
        if (localSubmissionKey is Guid key)
        {
            var service = _tasks as AccessChangeTaskApplicationService
                ?? throw new InvalidOperationException("No está disponible el registro de cambios locales.");
            var request = await service.RegisterLocalAsync(entity, command, key, ct);
            task = await service.LocalDetailAsync(request, ct);
        }
        else
        {
            var prepared = await (_tasks ?? throw new InvalidOperationException("No está disponible el servicio de gobierno de seguridad."))
                .PrepareEntityAsync(command, ct);
            task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar el cambio completo de seguridad.");
            var internalTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking()
                .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(SecurityDb, internalTaskId, entity.Id, ct);
        }
        await _audit.WriteCapturedChangeAsync("RequestSysSecurityChange", typeof(TEntity).Name, entity.PublicId,
            before, after, context: new { Operations = operations, TaskId = task.Id, ReasonRequirements = requirements },
            justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: ct, module: "Seguridad interna", category: "Gobierno",
            message: "Se registró la propuesta completa; la seguridad vigente se conserva hasta aplicarla.");
        return task;
    }

    public Task ApplyModelByInternalTaskIdAsync(long executionQueueItemId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(SecurityDb, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking()
                .SingleAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            var snapshot = await SecurityDb.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(SecurityDb, task.Id, task.EntityType,
                task.EntityId ?? 0, ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, SecuritySaveOperations, ct);
            if (checkpoint.Applied) return;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != "SecurityDefinition")
                throw new InvalidOperationException("La tarea no corresponde a una definición de seguridad.");
            if (task.EntityType == nameof(SysGroup)) await ApplyGroupModelAsync(task, snapshot, checkpoint, payload.RootElement, ct);
            else if (task.EntityType == nameof(SysRole)) await ApplyRoleModelAsync(task, snapshot, checkpoint, payload.RootElement, ct);
            else throw new InvalidOperationException("La entidad no admite aplicación de una definición de seguridad.");
            await checkpoint.CompleteAsync(SecurityDb, [], ct);
        }, cancellationToken, IsolationLevel.Serializable);

    private static IReadOnlyList<string> SecurityStateOperations(UpdateIntent intent, bool isActive)
        => ModelChangeOperations.ForChanges(intent.ChangedProperties.Any(x => x != "isActive"), false,
            intent.ChangedProperties.Contains("isActive"), isActive ? "Active" : "Inactive");
}
