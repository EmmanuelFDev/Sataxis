using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Libera la reserva interna de un retiro descartado antes de ejecutar.</summary>
internal static class AgileAssignmentRemovalReservation
{
    internal static bool IsRemoval(ExecutionQueueItem task) =>
        task.EntityType == nameof(PersonAgileRoleAssignment) && task.EntityId is > 0
        && task.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval
        && task.OperationType == ExecutionOperationTypes.RemoveRelation;

    internal static bool HasStarted(ExecutionQueueItem task) =>
        task.Attempts > 0 || task.StartedAt.HasValue || task.Status == ExecutionQueueStatuses.Running;

    internal static async Task<bool> ReleaseAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (!IsRemoval(task) || HasStarted(task)) return false;

        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
        if (snapshot is null || snapshot.IsDeleted || snapshot.ExecutionQueueItemId != task.Id
            || snapshot.EntityType != task.EntityType || snapshot.EntityId != task.EntityId
            || snapshot.AppliedAt.HasValue || snapshot.Status == AccessChangeSnapshotStatuses.Applied)
            return false;

        var previous = ReadPreviousStatus(snapshot.BeforeJson);
        if (previous is not ("Activo" or "Active" or "Temporal")) return false;

        // Actualizar sólo la reserva de esta tarea; no restaurar vigencia, relaciones ni una baja aplicada.
        var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleOrDefaultAsync(x =>
            x.Id == snapshot.EntityId && x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct);
        if (assignment is null || assignment.Status != "Pendiente de baja"
            || !assignment.RemovalRequestedAt.HasValue || assignment.RemovalCompletedAt.HasValue || assignment.RemovalFailedAt.HasValue)
            return false;
        if (await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => x.ParentExecutionQueueItemId == task.Id, ct)) return false;

        assignment.Status = previous;
        assignment.ExecutionQueueItemId = null;
        assignment.RemovalRequestedAt = null;
        assignment.RemovalReason = null;
        assignment.RemovalFailure = null;
        assignment.UpdatedAt = DateTimeOffset.UtcNow;
        return true;
    }

    private static string? ReadPreviousStatus(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String
                ? status.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
