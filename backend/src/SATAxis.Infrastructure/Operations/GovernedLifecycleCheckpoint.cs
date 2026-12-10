using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Valida la identidad y evidencia técnica de un comando; cada entidad conserva sus reglas y fotografías.</summary>
internal static class GovernedLifecycleCheckpoint
{
    public static async Task<AccessChangeEntitySnapshot> ReadAsync(
        SataxisDbContext db, long queueId, string entityType, long entityId, string jobType,
        string? operationVariant, CancellationToken cancellationToken, string operationType = ExecutionOperationTypes.Delete)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == queueId && !x.IsDeleted, cancellationToken);
        var snapshot = await db.AccessChangeEntitySnapshots
            .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == queueId && x.EntityType == entityType
                && x.EntityId == entityId && !x.IsDeleted, cancellationToken);
        if (task is null || snapshot is null || task.EntityType != entityType || task.EntityId != entityId
            || task.JobType != jobType || task.OperationType != operationType
            || task.Status != ExecutionQueueStatuses.Running)
            throw new InvalidOperationException("La tarea en ejecución no corresponde al comando ni a la entidad solicitados.");

        using var document = JsonDocument.Parse(task.PayloadJson);
        var payload = document.RootElement;
        if (payload.GetProperty("entityType").GetString() != entityType
            || payload.GetProperty("entityId").GetInt64() != entityId
            || payload.GetProperty("operationType").GetString() != operationType
            || payload.GetProperty("operationVariant").GetString() != operationVariant
            || !payload.GetProperty("execute").GetBoolean() || payload.GetProperty("dryRun").GetBoolean())
            throw new InvalidOperationException("La definición de la tarea no corresponde al comando aprobado.");
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("beforeJson").GetString(), snapshot.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("afterJson").GetString(), snapshot.AfterJson);
        using var before = JsonDocument.Parse(snapshot.BeforeJson);
        using var after = JsonDocument.Parse(snapshot.AfterJson);
        var version = before.RootElement.GetProperty("RowVersion").GetBytesFromBase64();
        if (version.Length != 8 || payload.GetProperty("baseRowVersion").GetString() != Convert.ToBase64String(version)
            || !version.AsSpan().SequenceEqual(after.RootElement.GetProperty("RowVersion").GetBytesFromBase64()))
            throw new InvalidOperationException("El comando no conserva la versión original de la entidad.");
        await ModelChangeApprovalGate.RequireAsync(db, queueId, cancellationToken, alreadyApplied: snapshot.AppliedAt.HasValue);
        return snapshot;
    }

    public static void RequireOriginalState(AccessChangeEntitySnapshot snapshot, byte[] freshVersion, object currentState)
    {
        using var before = JsonDocument.Parse(snapshot.BeforeJson);
        UpdateVersion.RequireMatch(before.RootElement.GetProperty("RowVersion").GetString(), freshVersion);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(currentState), snapshot.BeforeJson);
    }

    public static async Task MarkAppliedAsync(SataxisDbContext db, AccessChangeEntitySnapshot? snapshot, CancellationToken cancellationToken)
    {
        if (snapshot is null) return;
        snapshot.AppliedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }
}
