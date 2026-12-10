using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Registro y evidencia compartidos; cada catálogo conserva su contrato y sus validaciones.</summary>
internal static class GovernedCatalogCommand
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<OperationResult<T>> ExecuteAsync<T>(SataxisDbContext db,
        Func<CancellationToken, Task<OperationResult<T>>> action, CancellationToken ct)
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(db, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
                return await action(token);
            }, ct, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return OperationResult<T>.Validation(error.Message); }
        catch (ResourceVersionConflictException error) { return OperationResult<T>.Conflict(error.Message); }
        catch (DbUpdateConcurrencyException) { return OperationResult<T>.Conflict("El registro cambió. Recargue los datos antes de guardar."); }
    }

    internal static Task<bool> PendingAsync(SataxisDbContext db, string entityType, long entityId,
        CancellationToken ct, long? exceptTaskId = null) => ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking()
        .AnyAsync(x => !x.IsDeleted && x.EntityType == entityType && x.EntityId == entityId && x.Id != exceptTaskId
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Running
                || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Failed), ct);

    internal static async Task<bool> NeedsGovernanceAsync(SataxisDbContext db, string entityType,
        IReadOnlyList<string> operations, CancellationToken ct)
    {
        var governed = false;
        foreach (var operation in operations)
            governed |= (await ActionGovernancePolicyResolver.ResolveAsync(db, entityType, operation, ct)).ExecutionMode != ActionExecutionModes.Immediate;
        return governed;
    }

    internal static async Task<AccessChangeTaskDto> PrepareAsync<TEntity, TDefinition>(SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks, IAuditWriter audit, TEntity entity, TDefinition? before,
        TDefinition after, UpdateIntent? intent, IReadOnlyList<string> operations, string dependencies,
        string label, string? operationReason, CancellationToken ct, Guid? submissionKey = null,
        IReadOnlyList<string>? requiredResourcePermissions = null)
        where TEntity : PublicEntity where TDefinition : class
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            operations.Select(operation => new ModelChangePolicyScope(typeof(TEntity).Name, operation)).ToArray(), false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var command = new PrepareEntityAccessChangeTaskRequest(typeof(TEntity).Name, entity.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, operations[0], label,
            reason,
            before is null ? "{}" : JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), [],
            OperationVariant: "CatalogDefinition", ModelDefinitionJson: dependencies, UpdateIntent: intent,
            BaseRowVersion: before is null ? null : Convert.ToBase64String(entity.RowVersion), OperationTypes: operations,
            RequiredResourcePermissionKeys: requiredResourcePermissions);
        AccessChangeTaskDto task;
        if (submissionKey is Guid key)
        {
            var service = (AccessChangeTaskApplicationService)tasks;
            var request = await service.RegisterLocalAsync(entity, command, key, ct);
            task = await service.LocalDetailAsync(request, ct);
        }
        else
        {
            var result = await tasks.PrepareEntityAsync(command, ct);
            await CaptureAsync<TEntity>(db, entity, result, ct);
            task = (AccessChangeTaskDto)result.Value!;
        }
        await audit.WriteCapturedChangeAsync("RequestModelChange", typeof(TEntity).Name, entity.PublicId,
            before, after, context: new { Operations = operations, TaskId = task.Id, ReasonRequirements = requirements },
            justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: ct, message: "Se registró la propuesta completa; la definición vigente se conserva hasta aplicarla.");
        return task;
    }

    internal static async Task<AccessChangeTaskDto> ApplyAcceptedAsync(SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks, AccessChangeTaskDto task,
        Func<ModelChangeRequest, CancellationToken, Task<string>> apply, CancellationToken ct)
    {
        var request = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var service = (AccessChangeTaskApplicationService)tasks;
        var applied = await service.ApplyAtSaveAsync(request, apply, ct);
        return await service.LocalDetailAsync(applied, ct);
    }

    internal static async Task CaptureAsync<TEntity>(SataxisDbContext db, TEntity entity, UseCaseResponse result,
        CancellationToken ct) where TEntity : PublicEntity
    {
        var task = RequireTask(result, "No se pudo registrar el comando gobernado completo.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(db, taskId, entity.Id, ct);
    }

    internal static AccessChangeTaskDto RequireTask(UseCaseResponse result, string context)
    {
        if ((int)result.Status < 400 && result.Value is AccessChangeTaskDto task) return task;
        // Los casos de uso exponen { message } o { error }; conservar el detalle al abortar.
        var error = JsonSerializer.SerializeToElement(result.Value, Json);
        var cause = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message)
            && message.ValueKind == JsonValueKind.String ? message.GetString()
            : error.ValueKind == JsonValueKind.Object && error.TryGetProperty("error", out var detail)
                && detail.ValueKind == JsonValueKind.String ? detail.GetString() : null;
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(cause) ? context : $"{context} {cause}");
    }

    internal static async Task<(ExecutionQueueItem Task, AccessChangeEntitySnapshot Snapshot,
        GovernedCommandApplicationCheckpoint Checkpoint)> ReadAsync(SataxisDbContext db, long taskId,
        string entityType, IReadOnlyCollection<string> allowedOperations, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, entityType,
            task.EntityId ?? 0, ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, allowedOperations, ct);
        return (task, snapshot, checkpoint);
    }

    internal static async Task<GovernedCommandApplicationCheckpoint?> ValidateDeletionAsync<TEntity>(SataxisDbContext db,
        TEntity entity, long? taskId, string beforeJson, CancellationToken ct) where TEntity : PublicEntity
    {
        if (!taskId.HasValue) return null;
        var (_, snapshot, checkpoint) = await ReadAsync(db, taskId.Value, typeof(TEntity).Name, [ExecutionOperationTypes.Delete], ct);
        checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
        if (!checkpoint.Applied)
        {
            checkpoint.RequireVersion(entity.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(beforeJson, snapshot.BeforeJson);
        }
        return checkpoint;
    }
}
