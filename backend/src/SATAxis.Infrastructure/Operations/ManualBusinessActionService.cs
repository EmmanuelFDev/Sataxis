using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Adapta intenciones manuales al motor de modelo; la ejecución técnica conserva su propio gobierno.</summary>
public sealed partial class ManualBusinessActionService(
    SataxisDbContext db, IAuditWriter audit, IAccessChangeTaskApplicationService tasks,
    IAccessRemediationTaskService remediation, IAccessReconciliationService reconciliation,
    IAccessCatalogPublicBoundaryService publicBoundary, IApplicationConnectorAccountRecipientAccessService recipients,
    IScheduledJobService jobs, IResourcePermissionEvaluator permissions) : IManualBusinessActionService
{
    public const string Variant = "ManualBusinessAction";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] PendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Failed];

    private Task<T> TransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
            return await action(token);
        }, ct, IsolationLevel.Serializable);

    private async Task<AccessChangeTaskDto?> PrepareAsync<TEntity, TCommand>(TEntity entity, string operation,
        string reason, object before, object after, TCommand command, IReadOnlyList<long> people, CancellationToken ct,
        string? governanceEntityType = null, IReadOnlyList<Guid>? recoveryOrigins = null,
        Action<ModelChangeRequest>? registerDecision = null, IReadOnlyList<string>? requiredPermissions = null)
        where TEntity : PublicEntity
    {
        var definition = JsonSerializer.Serialize(command, Json);
        var resourceIds = entity is AccessDeviation { AccessDeviationCaseId: long caseId }
            ? await db.AccessDeviations.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && x.AccessDeviationCaseId == caseId).Select(x => x.Id).ToArrayAsync(ct)
            : new[] { entity.Id };
        if (entity is AccessDeviation deviation && await OpenDecisions(db, deviation).SingleOrDefaultAsync(ct) is { } existing)
        {
            using var frozen = JsonDocument.Parse(existing.PayloadJson);
            if (existing.OperationType == operation && frozen.RootElement.GetProperty("modelDefinitionJson").GetString() == definition)
                return await tasks.GetByIdAsync(existing.PublicId, ct)
                    ?? throw new InvalidOperationException("No se encontró la resolución pendiente.");
            throw new InvalidOperationException("El hallazgo ya tiene una resolución pendiente.");
        }
        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == typeof(TEntity).Name && x.EntityId.HasValue && resourceIds.Contains(x.EntityId.Value)
                && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && PendingStatuses.Contains(x.Status)
                && (recoveryOrigins == null || !recoveryOrigins.Contains(x.PublicId)))
            .ToListAsync(ct);
        foreach (var item in pending)
        {
            using var payload = JsonDocument.Parse(item.PayloadJson);
            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant) || variant.GetString() != Variant) continue;
            if (item.OperationType == operation && payload.RootElement.GetProperty("modelDefinitionJson").GetString() == definition)
                return await tasks.GetByIdAsync(item.PublicId, ct)
                    ?? throw new InvalidOperationException("No se encontró la solicitud manual ya registrada.");
            throw new InvalidOperationException("El recurso tiene otra operación manual pendiente. Finalice o descarte esa solicitud antes de iniciar otra.");
        }
        if (registerDecision is not null && entity is AccessDeviation decision
            && LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key)
        {
            var service = (AccessChangeTaskApplicationService)tasks;
            var local = await service.RegisterLocalAsync(decision, new(nameof(AccessDeviation), decision.Id,
                ExecutionQueueTypes.OperationalCatalogLifecycle, operation,
                AccessTaskOperationLabels.Model(ExecutionQueueTypes.OperationalCatalogLifecycle, operation, nameof(AccessDeviation)),
                reason, JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), people,
                OperationVariant: Variant, ModelDefinitionJson: definition, BaseRowVersion: Convert.ToBase64String(decision.RowVersion), RequiredResourcePermissionKeys: requiredPermissions), key, ct);
            registerDecision(local);
            return await service.LocalDetailAsync(local, ct);
        }
        if ((await ActionGovernancePolicyResolver.ResolveAsync(db, governanceEntityType ?? typeof(TEntity).Name, operation, ct)).ExecutionMode == ActionExecutionModes.Immediate)
        {
            await ModelChangeAdmissionGuard.RequireProposalAsync(db, new(typeof(TEntity).Name, entity.Id,
                ExecutionQueueTypes.OperationalCatalogLifecycle, operation, "Operación manual", reason,
                JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), people,
                OperationVariant: Variant, ModelDefinitionJson: definition, InternalAdmissionOriginTaskIds: recoveryOrigins), ct);
            return null;
        }
        var label = AccessTaskOperationLabels.Model(ExecutionQueueTypes.OperationalCatalogLifecycle, operation, typeof(TEntity).Name);
        var prepared = await tasks.PrepareEntityAsync(new(typeof(TEntity).Name, entity.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, operation, label, reason,
            JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), people,
            OperationVariant: Variant, ModelDefinitionJson: definition, BaseRowVersion: Convert.ToBase64String(entity.RowVersion),
            GovernanceEntityType: governanceEntityType, InternalAdmissionOriginTaskIds: recoveryOrigins,
            RequiredResourcePermissionKeys: requiredPermissions), ct);
        await GovernedCatalogCommand.CaptureAsync(db, entity, prepared, ct);
        var task = (AccessChangeTaskDto)prepared.Value!;
        var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            [new(governanceEntityType ?? typeof(TEntity).Name, operation)], false, ct);
        await audit.WriteCapturedChangeAsync("RequestManualBusinessAction", typeof(TEntity).Name, entity.PublicId,
            before, after, context: new { TaskId = task.Id }, justification: reason,
            required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: ct, message: "Se registró la operación manual completa; se ejecutará cuando se satisfaga su gobierno.");
        return task;
    }

    public Task<ManualBusinessActionExecutionResult> ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => TransactionAsync(async ct =>
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant) || variant.GetString() != Variant)
                throw new InvalidOperationException("La tarea no corresponde a una operación manual gobernada.");
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, task.Id, task.EntityType!, task.EntityId ?? 0,
                ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, AllowedOperations(task.EntityType), ct);
            checkpoint.RequireOperations([task.OperationType]);
            if (checkpoint.Applied)
                return JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!["manualResult"]?.Deserialize<ManualBusinessActionExecutionResult>(Json)
                    ?? throw new InvalidOperationException("La operación aplicada no conserva su comprobante de resultado.");
            var definition = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
                ?? throw new InvalidOperationException("La tarea no conserva la intención manual aprobada.");
            var reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea manual no conserva la procedencia de su Motivo.");
            var reason = payload.RootElement.TryGetProperty("reason", out var savedReason) && savedReason.ValueKind == JsonValueKind.String
                ? savedReason.GetString() ?? string.Empty : string.Empty;
            var result = task.EntityType switch
            {
                nameof(AccessDeviation) or nameof(CertificationItem) => await ApplyDeviationAsync(task, definition, checkpoint, reasonContext, ct),
                nameof(Person) or nameof(Account) => await ApplySynchronizationAsync(task, definition, ct),
                nameof(ScheduledJob) => await ApplyJobAsync(task, definition, ct),
                _ => throw new InvalidOperationException("La entidad no admite esta operación manual.")
            };
            var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!.AsObject();
            state["manualResult"] = JsonSerializer.SerializeToNode(result, Json);
            snapshot.ApplicationCheckpointJson = state.ToJsonString();
            await checkpoint.CompleteAsync(db, ReadPeople(snapshot.AfterJson), ct);
            var resource = await NotificationResourceState.FindAsync(db, task.EntityType!, task.EntityId, ct)
                ?? throw new InvalidOperationException("No se encontró el recurso de la operación manual aplicada.");
            await audit.WriteOperationReasonAsync("ApplyManualBusinessAction", task.EntityType!, resource.PublicId,
                null, result, reason, reasonContext, ct, message: result.Message);
            if (task.EntityType == nameof(Account) && task.OperationType == ExecutionOperationTypes.SynchronizeAccess)
                await FormalCatalogNotice.CaptureAsync(db, await db.Accounts.SingleAsync(account => account.Id == task.EntityId, ct),
                    [ExecutionOperationTypes.SynchronizeAccess], ReadPeople(snapshot.AfterJson), ct, task.Id, processOnly: true);
            if (task.EntityType == nameof(Person) && task.OperationType == ExecutionOperationTypes.SynchronizeAccess)
                await FormalCatalogNotice.CaptureAsync(db, await db.Persons.SingleAsync(person => person.Id == task.EntityId, ct),
                    [ExecutionOperationTypes.SynchronizeAccess], ReadPeople(snapshot.AfterJson), ct, task.Id, processOnly: true);
            if (task.EntityType == nameof(AccessDeviation) && task.OperationType is ExecutionOperationTypes.AcceptRisk or ExecutionOperationTypes.MarkFalsePositive)
                await DeviationDecisionNotice.CaptureAsync(db, await db.AccessDeviations.SingleAsync(x => x.Id == task.EntityId, ct), task.OperationType, ct, task.Id);
            return result;
        }, cancellationToken);

    private static string[] AllowedOperations(string? entityType) => entityType switch
    {
        nameof(CertificationItem) => [ExecutionOperationTypes.Grant, ExecutionOperationTypes.Revoke],
        nameof(AccessDeviation) => [ExecutionOperationTypes.Grant, ExecutionOperationTypes.Revoke,
            ExecutionOperationTypes.AcceptRisk, ExecutionOperationTypes.MarkFalsePositive],
        nameof(Person) or nameof(Account) => [ExecutionOperationTypes.SynchronizeAccess],
        nameof(ScheduledJob) => [ExecutionOperationTypes.RunManually],
        _ => []
    };

    private Task<Guid?> PublicIdAsync<TEntity>(long? id, CancellationToken ct) where TEntity : PublicEntity
        => db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);

    private static long[] ReadPeople(string snapshot)
    {
        using var document = JsonDocument.Parse(snapshot);
        return document.RootElement.TryGetProperty("personInternalId", out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) && id > 0 ? [id] : [];
    }

    private static string PendingMessage(AccessChangeTaskDto task) => task.ApprovalRequirements.Any(x => x.RequiredApprovalCount > x.ApprovalCount)
        ? "Se solicitó la aprobación para realizar la operación."
        : "Se registró la operación gobernada. Consulte su tarea para ver el despacho y el resultado.";
}
