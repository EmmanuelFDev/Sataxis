using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Registro y evidencia común; cada editor conserva sus validaciones y su aplicación.</summary>
internal sealed class TechnicalConfigurationModelCommand(
    ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot, GovernedCommandApplicationCheckpoint checkpoint)
{
    internal static readonly string[] SaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.RotateCredentials];
    public bool Applied => checkpoint.Applied;
    public bool IsCreation => checkpoint.OperationType == ExecutionOperationTypes.Create;
    public OperationReasonContinuation OperationReason => checkpoint.OperationReason;
    public long? RequestedBySysUserId => task.RequestedBySysUserId;
    public string? ProtectedCredentials => ReadProtectedCredentials(snapshot);
    public RecipientRetentionReviewIntent? RetentionReview =>
        (JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "{}") as JsonObject)?["recipientRetentionReview"]
            ?.Deserialize<RecipientRetentionReviewIntent>();

    internal static string? ReadProtectedCredentials(AccessChangeEntitySnapshot snapshot)
        => (JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "{}") as JsonObject)?["protectedCredentials"]?.GetValue<string>();

    public static Task<bool> HasPendingAsync(SataxisDbContext db, string entityType, long id, long? excludedTaskId, CancellationToken ct, bool includeDeletion = true)
        => ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == entityType && x.EntityId == id && x.Id != excludedTaskId
            // Una lectura ya fallida no contiene una propuesta de definición pendiente.
            // Debe permitir corregir su configuración antes de reintentar el mismo trabajo.
            && !(x.JobType == ExecutionQueueTypes.ConnectorRead && x.Status == ExecutionQueueStatuses.Failed)
            && (includeDeletion || x.OperationType != ExecutionOperationTypes.Delete)
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), ct);

    public static async Task<bool> RequiresGovernanceAsync(SataxisDbContext db, string entityType, IReadOnlyList<string> operations, CancellationToken ct)
    {
        var governed = false;
        foreach (var operation in operations)
            governed |= (await ActionGovernancePolicyResolver.ResolveAsync(db, entityType, operation, ct)).ExecutionMode != ActionExecutionModes.Immediate;
        return governed;
    }

    public static async Task<UseCaseResponse> PrepareAsync<TEntity, TDefinition>(SataxisDbContext db,
        IAccessChangeTaskApplicationService? tasks, IAuditWriter audit, TEntity entity, string variant,
        TDefinition? before, TDefinition after, UpdateIntent? intent, IReadOnlyList<string> operations, string contextJson,
        object response, CancellationToken ct, string? protectedCredentials = null, string? reason = null,
        RecipientRetentionReviewIntent? retentionReview = null,
        IReadOnlyList<string>? requiredPermissions = null) where TEntity : PublicEntity where TDefinition : class
    {
        if (tasks is null) throw new InvalidOperationException("El servicio de gobierno de configuración técnica no está disponible.");
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            operations.Select(operation => new ModelChangePolicyScope(typeof(TEntity).Name, operation)).ToArray(), false, ct);
        reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
        var prepared = await tasks.PrepareEntityAsync(new(typeof(TEntity).Name, entity.Id, ExecutionQueueTypes.TechnicalCatalogLifecycle,
            operations[0], "Guardar configuración técnica", reason,
            before is null ? "{}" : JsonSerializer.Serialize(before, ConsoleUpdateExecution.Json), JsonSerializer.Serialize(after, ConsoleUpdateExecution.Json), [],
            OperationVariant: variant, ModelDefinitionJson: contextJson, UpdateIntent: intent,
            BaseRowVersion: before is null ? null : Convert.ToBase64String(entity.RowVersion), OperationTypes: operations,
            RequiredResourcePermissionKeys: requiredPermissions), ct);
        var governedTask = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar el cambio de configuración técnica.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(x => x.PublicId == governedTask.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(db, taskId, entity.Id, ct);
        if (protectedCredentials is not null || retentionReview?.Requested == true)
        {
            // El checkpoint es evidencia privada: nunca se proyecta en la tarea ni en auditoría.
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!.AsObject();
            if (protectedCredentials is not null) state["protectedCredentials"] = protectedCredentials;
            if (retentionReview?.Requested == true) state["recipientRetentionReview"] = JsonSerializer.SerializeToNode(retentionReview);
            snapshot.ApplicationCheckpointJson = state.ToJsonString();
            await db.SaveChangesAsync(ct);
        }
        await audit.WriteCapturedChangeAsync("RequestTechnicalConfigurationChange", typeof(TEntity).Name, entity.PublicId,
            before, after, context: new { TaskId = governedTask.Id, Operations = operations, UpdateIntent = intent },
            justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: ct, module: "Conectores", category: "Gobierno",
            message: "Se registró el cambio completo; la configuración vigente se conserva hasta su aplicación.");
        var result = JsonSerializer.SerializeToNode(response, ConsoleUpdateExecution.Json) as JsonObject
            ?? throw new InvalidOperationException("La respuesta de configuración técnica no es válida.");
        result["governedTask"] = JsonSerializer.SerializeToNode(governedTask, ConsoleUpdateExecution.Json);
        return UseCaseResponse.Ok(result);
    }

    public static async Task<TechnicalConfigurationModelCommand?> ReadAsync(SataxisDbContext db, long? taskId,
        string entityType, long entityId, string variant, CancellationToken ct)
    {
        if (!taskId.HasValue) return null;
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, entityType, entityId,
            ExecutionQueueTypes.TechnicalCatalogLifecycle, snapshot.AfterJson, SaveOperations, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (payload.RootElement.GetProperty("operationVariant").GetString() != variant)
            throw new InvalidOperationException("La tarea no corresponde a este editor de configuración técnica.");
        return new(task, snapshot, checkpoint);
    }

    public void Require<TPut, TDefinition>(byte[] version, TPut before, TPut after, IReadOnlyList<string> operations,
        string contextJson, Func<TPut, TDefinition> definition, params string[] requestOnlyProperties) where TPut : PutRequest
    {
        checkpoint.RequireVersion(version);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var (baseVersion, _) = GovernedModelUpdateIntent.Require<TPut>(task, snapshot, payload.RootElement, requestOnlyProperties);
        if (!IsCreation) checkpoint.RequireBaseVersion(baseVersion);
        checkpoint.RequireOperations(operations);
        if (!IsCreation) GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(definition(before), ConsoleUpdateExecution.Json), snapshot.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(definition(after), ConsoleUpdateExecution.Json), snapshot.AfterJson);
        GovernedModelUpdateIntent.RequireSameJson(contextJson, payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
    }

    public async Task CompleteAsync(SataxisDbContext db, CancellationToken ct)
    {
        var tracked = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.Id == snapshot.Id, ct);
        var state = JsonNode.Parse(tracked.ApplicationCheckpointJson!)!.AsObject();
        state.Remove("protectedCredentials");
        tracked.ApplicationCheckpointJson = state.ToJsonString();
        await checkpoint.CompleteAsync(db, [], ct);
    }

    internal static void DiscardProtectedCredentials(AccessChangeEntitySnapshot snapshot)
    {
        if (snapshot.AppliedAt.HasValue || snapshot.EntityType is not (nameof(TechnicalConnection) or nameof(SysUser))
            || snapshot.ApplicationCheckpointJson is null) return;
        var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson)!.AsObject();
        if (state.Remove("protectedCredentials")) snapshot.ApplicationCheckpointJson = state.ToJsonString();
    }
}
