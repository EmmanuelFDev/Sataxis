using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Versión e idempotencia de comandos gobernados; no contiene campos de negocio.</summary>
internal sealed class GovernedCommandApplicationCheckpoint(
    ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot, string version)
{
    public bool Applied => snapshot.AppliedAt.HasValue;
    internal string CapturedVersion => version;
    public string OperationType => task.OperationType;
    public OperationReasonContinuation OperationReason => OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
        ?? throw new InvalidOperationException("El comando gobernado no conserva la procedencia de Motivo.");
    public void RequireOperations(IReadOnlyList<string> operations)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        ModelChangeOperations.RequireCoverage(payload.RootElement, operations, task.OperationType);
    }

    public void RequirePolicyScopes(IReadOnlyList<ModelChangePolicyScope> scopes)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var declared = ModelChangeApprovalRequirements.Read(payload.RootElement);
        var expected = payload.RootElement.TryGetProperty("businessPolicyScopes", out _)
            ? ModelBusinessActionScopes.Resolve(scopes, payload.RootElement) : scopes;
        if (!declared.Select(x => x.FlowKey).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(x => x.Key)))
            throw new InvalidOperationException("Las aprobaciones no cubren todas las entidades y operaciones del guardado completo.");
    }
    public IReadOnlyList<long> PersonIds => ReadState(snapshot)["personIds"]?.Deserialize<long[]>()
        ?? throw new InvalidOperationException("El comando aplicado no conserva su población afectada.");

    public void RequireRemovalDirection(bool removed)
    {
        if (removed != (task.OperationType == ExecutionOperationTypes.RemoveRelation))
            throw new InvalidOperationException("La dirección del comando no corresponde a la operación aprobada.");
    }

    // Debe invocarse en la transacción de registro, después de asociar la tarea a la entidad.
    public static async Task CaptureAsync<T>(SataxisDbContext db, long taskId, long entityId, CancellationToken ct)
        where T : PublicEntity
    {
        var entity = await db.Set<T>().AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == entityId, ct);
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (task.EntityType != typeof(T).Name || task.EntityId != entityId)
            throw new InvalidOperationException("La tarea no corresponde a la entidad del comando.");
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId
            && x.EntityType == typeof(T).Name && x.EntityId == entityId && !x.IsDeleted, ct);
        if (snapshot.ApplicationCheckpointJson is not null)
            throw new InvalidOperationException("El comando ya conserva una versión de aplicación; no puede reemplazarse.");
        snapshot.ApplicationCheckpointJson = new JsonObject
        {
            ["rowVersion"] = Convert.ToBase64String(entity.RowVersion),
            ["payloadHash"] = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(task.PayloadJson)
        }.ToJsonString();
        await db.SaveChangesAsync(ct);
    }

    public static async Task<GovernedCommandApplicationCheckpoint> ReadAsync(
        SataxisDbContext db, long? taskId, string entityType, long entityId, string jobType,
        string afterJson, IReadOnlyCollection<string> operations, CancellationToken ct)
    {
        if (taskId is not > 0)
            throw new InvalidOperationException("El comando necesita una tarea gobernada identificada.");
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (task.Status != ExecutionQueueStatuses.Running || task.EntityType != entityType
            || task.EntityId != entityId || task.JobType != jobType || !operations.Contains(task.OperationType))
            throw new InvalidOperationException("La tarea no puede aplicar este comando.");
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id
            && x.EntityType == entityType && x.EntityId == entityId && !x.IsDeleted, ct);
        await db.Entry(snapshot).ReloadAsync(ct);
        var state = ReadState(snapshot);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (state["payloadHash"]?.GetValue<string>() != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(task.PayloadJson)
            || !SameJson(afterJson, snapshot.AfterJson)
            || !SameJson(payload.RootElement.GetProperty("afterJson").GetString(), snapshot.AfterJson)
            || !SameJson(payload.RootElement.GetProperty("beforeJson").GetString(), snapshot.BeforeJson))
            throw new InvalidOperationException("El comando no conserva la evidencia aprobada de la tarea.");
        if (!snapshot.AppliedAt.HasValue) await ModelChangeApprovalGate.RequireAsync(db, task.Id, ct);
        return new(task, snapshot, state["rowVersion"]?.GetValue<string>()
            ?? throw new InvalidOperationException("El comando no conserva su versión de aplicación."));
    }

    public void RequireBaseVersion(string? proposalVersion)
    {
        if (proposalVersion != version) throw new InvalidOperationException("La versión base no coincide con la evidencia de registro del comando.");
    }

    public void RequireVersion(byte[] current) => UpdateVersion.RequireMatch(version, current);

    public async Task CompleteAsync(SataxisDbContext db, IEnumerable<long> personIds, CancellationToken ct)
    {
        var state = ReadState(snapshot);
        state["personIds"] = JsonSerializer.SerializeToNode(personIds.Distinct().Order().ToArray());
        snapshot.ApplicationCheckpointJson = state.ToJsonString();
        snapshot.AppliedAt = DateTimeOffset.UtcNow;
        snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
        await db.SaveChangesAsync(ct);
    }

    private static JsonObject ReadState(AccessChangeEntitySnapshot snapshot) =>
        JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "null") as JsonObject
        ?? throw new InvalidOperationException("La tarea no conserva el checkpoint del comando; no puede aplicarse sin evidencia.");

    private static bool SameJson(string? left, string right) => left is not null
        && JsonNode.DeepEquals(JsonNode.Parse(left), JsonNode.Parse(right));
}
