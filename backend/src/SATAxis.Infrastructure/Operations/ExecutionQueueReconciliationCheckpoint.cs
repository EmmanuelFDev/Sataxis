using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Agrega un alcance inmutable sin reemplazar el progreso, la reserva ni las aprobaciones.</summary>
internal static class ExecutionQueueReconciliationCheckpoint
{
    internal static async Task<PolicyAccessReconciliationScope> CaptureAsync(SataxisDbContext db,
        ExecutionQueueItem expected, long personId, PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("El alcance operativo se conserva fuera de la transacción de negocio.");
        var current = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == expected.Id, ct);
        RequireOwner(current, expected);
        var existing = PolicyAccessReconciliationCheckpoint.Read(current.ResultJson);
        if (existing is not null) return RequireScope(existing, current, personId, scope);
        var checkpoint = new PolicyAccessReconciliationCheckpoint(current.EntityType, current.EntityId!.Value,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope });
        if (db.Database.IsSqlServer())
        {
            using var document = JsonDocument.Parse(checkpoint.Write("{}"));
            var value = document.RootElement.GetProperty(PolicyAccessReconciliationCheckpoint.ResultProperty).GetRawText();
            var path = "$." + PolicyAccessReconciliationCheckpoint.ResultProperty;
            // JSON_MODIFY actúa sobre el resultado vigente dentro de una única escritura.
            // Un latido intercalado no invalida el alcance ni pierde otros miembros del resultado.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE sataxis.ExecutionQueueItem
                SET ResultJson = JSON_MODIFY(ResultJson, {path}, JSON_QUERY({value})), UpdatedAt = SYSUTCDATETIME()
                WHERE Id = {expected.Id} AND PublicId = {expected.PublicId} AND IsDeleted = 0
                  AND Status = {ExecutionQueueStatuses.Running} AND Attempts = {expected.Attempts}
                  AND LockedByWorkerName = {expected.LockedByWorkerName} AND LockedUntil > SYSDATETIMEOFFSET()
                  AND JobType = {expected.JobType} AND EntityType = {expected.EntityType} AND EntityId = {expected.EntityId}
                  AND PayloadJson COLLATE Latin1_General_100_BIN2 = {expected.PayloadJson}
                  AND JSON_QUERY(ResultJson, {path}) IS NULL
                """, ct);
        }
        else
        {
            var tracked = await db.ExecutionQueueItems.SingleAsync(x => x.Id == current.Id, ct);
            await db.Entry(tracked).ReloadAsync(ct);
            RequireOwner(tracked, expected);
            tracked.ResultJson = checkpoint.Write(tracked.ResultJson);
            await db.SaveChangesAsync(ct);
        }
        current = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == expected.Id, ct);
        RequireOwner(current, expected);
        return RequireScope(PolicyAccessReconciliationCheckpoint.Read(current.ResultJson)
            ?? throw new InvalidOperationException("No se pudo conservar el alcance de sincronización."), current, personId, scope);
    }

    private static void RequireOwner(ExecutionQueueItem current, ExecutionQueueItem expected)
    {
        if (expected.EntityId is not > 0 || string.IsNullOrWhiteSpace(expected.LockedByWorkerName)
            || current.IsDeleted || current.Status != ExecutionQueueStatuses.Running || current.Attempts != expected.Attempts
            || current.JobType != expected.JobType || current.JobType != ExecutionQueueTypes.AccessRemediationExecution
            || current.PublicId != expected.PublicId || current.EntityType != expected.EntityType || current.EntityId != expected.EntityId
            || current.LockedByWorkerName != expected.LockedByWorkerName || current.PayloadJson != expected.PayloadJson
            || current.LockedUntil is null || current.LockedUntil <= DateTimeOffset.UtcNow)
            throw new SataxisExecutionException("ACCESS_SYNCHRONIZATION_CHECKPOINT_AUTHORITY_CHANGED",
                "La reserva o la intención de la sincronización cambió antes de conservar su alcance.", false,
                "Revise el propietario y el estado del trabajo antes de continuar.",
                resultJson: "{\"phase\":\"ConservarAlcanceSincronizacion\",\"externalMutationStarted\":false}");
    }

    private static PolicyAccessReconciliationScope RequireScope(PolicyAccessReconciliationCheckpoint checkpoint,
        ExecutionQueueItem current, long personId, PolicyAccessReconciliationScope proposed)
    {
        if (checkpoint.EntityType != current.EntityType || checkpoint.EntityId != current.EntityId
            || !checkpoint.PersonScopes.TryGetValue(personId, out var scope))
            throw new InvalidOperationException("La sincronización no coincide con su alcance persistido.");
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(scope), JsonSerializer.Serialize(proposed));
        return scope;
    }
}
