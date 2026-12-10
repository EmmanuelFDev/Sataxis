using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Se ejecuta dentro de la transacción serializable del plan; conserva las tareas técnicas compartidas.</summary>
internal static class AssignmentPlanTaskCancellation
{
    // Una cancelación aprobada puede preceder las transiciones futuras de su propio plan.
    // Esto sólo omite su orden en la cola: las reservas Running y la versión del plan siguen vigentes.
    public static async Task<HashSet<long>> ResolvePlannedTransitionOrderingBypassIdsAsync(
        SataxisDbContext db, ExecutionQueueItem cancellation, CancellationToken ct)
    {
        var terminalContinuations = await PersonEmploymentTermination.ResolveOrderingBypassAsync(db, cancellation, ct);
        if (terminalContinuations.Count > 0) return terminalContinuations;
        if (cancellation.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle || !cancellation.EntityId.HasValue)
            return [];
        using var payload = JsonDocument.Parse(cancellation.PayloadJson);
        if (!payload.RootElement.TryGetProperty("operationVariant", out var variantElement)) return [];
        var variant = variantElement.GetString();
        IQueryable<ExecutionQueueItem> transitions;
        if (cancellation.EntityType == nameof(PersonOrganizationalAssignment))
        {
            transitions = db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => !x.IsDeleted
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == cancellation.EntityId);
            if (variant == PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation
                && cancellation.OperationType == ExecutionOperationTypes.Delete)
            {
                // La baja de una asignación futura cancela sus propias transiciones de alta y cierre.
            }
            else if (cancellation.OperationType == ExecutionOperationTypes.Delete && variant is null
                && payload.RootElement.TryGetProperty("modelDefinitionJson", out var closingDefinition)
                && closingDefinition.ValueKind == JsonValueKind.String)
            {
                var closing = JsonSerializer.Deserialize<OrganizationalClosureMovementPlan>(closingDefinition.GetString()!);
                if (closing is null) return [];
                var movement = await db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.Id == closing.MovementId && x.TargetAssignmentId == cancellation.EntityId
                    && x.ReturnAssignmentId == closing.ReturnAssignmentId && x.CancelledAt == null, ct);
                if (movement is null) return [];
                var restored = await ModelChangeAdmissionGuard.PlannedReturnForOrderingAsync(db, cancellation, movement, ct);
                transitions = db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => !x.IsDeleted
                    && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && x.EntityType == nameof(PersonOrganizationalAssignment)
                    && x.EntityId == closing.ReturnAssignmentId
                    && (x.ParentExecutionQueueItemId == movement.PreparationQueueItemId || x.Id == restored));
            }
            else if (cancellation.OperationType == ExecutionOperationTypes.UpdateAttributes
                && variant is OrganizationalPlanOperations.CancelMovement or OrganizationalPlanOperations.CompensateMovement
                    or OrganizationalPlanOperations.CancelReturn or OrganizationalPlanOperations.CancelClosure)
            {
                if (!payload.RootElement.TryGetProperty("modelDefinitionJson", out var definitionElement)
                    || definitionElement.ValueKind != JsonValueKind.String) return [];
                var definition = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(definitionElement.GetString()!);
                if (definition is null) return [];
                if (variant == OrganizationalPlanOperations.CancelClosure)
                {
                    transitions = definition.ClosureQueueId.HasValue
                        ? transitions.Where(x => x.ParentExecutionQueueItemId == definition.ClosureQueueId || x.Id == definition.ClosureQueueId
                            || x.OperationType == ExecutionOperationTypes.AssignRelation && x.AvailableAt > DateTimeOffset.UtcNow)
                        : transitions.Where(x => x.OperationType == ExecutionOperationTypes.RemoveRelation
                            || x.OperationType == ExecutionOperationTypes.AssignRelation && x.AvailableAt > DateTimeOffset.UtcNow);
                }
                else
                {
                    var movement = await db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x =>
                        x.Id == definition.MovementId && x.TargetAssignmentId == cancellation.EntityId
                        && x.CancelledAt == null
                        && (x.CompensatedAt == null || variant == OrganizationalPlanOperations.CancelReturn), ct);
                    if (movement is null) return [];
                    var restored = await ModelChangeAdmissionGuard.PlannedReturnForOrderingAsync(db, cancellation, movement, ct);
                    transitions = db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => !x.IsDeleted
                        && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                        && x.EntityType == nameof(PersonOrganizationalAssignment)
                        && (x.EntityId == movement.TargetAssignmentId || x.EntityId == movement.ReturnAssignmentId)
                        && (x.ParentExecutionQueueItemId == movement.PreparationQueueItemId || x.Id == restored));
                }
            }
            else return [];
        }
        else if (cancellation.EntityType == nameof(PersonAgileRoleAssignment)
            && cancellation.OperationType == ExecutionOperationTypes.UpdateAttributes
            && variant == AgileAssignmentPlanOperations.EditValidity)
        {
            var after = payload.RootElement.GetProperty("afterJson").GetString()!;
            if (!TemporalValidityAuthorization.TryStart(after, out var start)
                || !TemporalValidityAuthorization.TryEnd(after, out var end)) return [];
            const string activation = "AgileActivation:PersonAgileRoleAssignment:";
            const string expiration = "AgileExpiration:PersonAgileRoleAssignment:";
            var newStart = start.HasValue ? activation + start.Value.UtcTicks : null;
            var newEnd = end.HasValue ? expiration + end.Value.UtcTicks : null;
            transitions = db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => !x.IsDeleted && x.Attempts == 0
                && x.EntityId == cancellation.EntityId
                && (x.RequestSource == "SATAxis.AgileValidity" && x.EntityType.StartsWith(activation) && x.EntityType != newStart
                    || x.RequestSource == "SATAxis.AgileExpiration" && x.EntityType.StartsWith(expiration) && x.EntityType != newEnd));
        }
        else if (cancellation.EntityType == nameof(PersonAgileRoleAssignment)
            && cancellation.OperationType == ExecutionOperationTypes.UpdateAttributes
            && variant is AgileAssignmentPlanOperations.Close or AgileAssignmentPlanOperations.CancelClosure
                or AgileAssignmentPlanOperations.CancelFuture or AgileAssignmentPlanOperations.ExtendValidity)
        {
            transitions = db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => !x.IsDeleted
                && x.EntityId == cancellation.EntityId
                && (x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:")
                    || variant == AgileAssignmentPlanOperations.CancelFuture
                        && x.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:")));
        }
        else return [];
        return (await transitions.Where(x => x.Status != ExecutionQueueStatuses.Running)
            .Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
    }

    public static async Task CancelAsync(SataxisDbContext db, IReadOnlyCollection<ExecutionQueueItem> roots,
        DateTimeOffset now, CancellationToken ct, string reason = "Se canceló la programación de esta asignación desde Identidad.")
    {
        var tasks = roots.ToList();
        var frontier = tasks.Select(x => x.Id).ToArray();
        var visited = frontier.ToHashSet();
        while (frontier.Length > 0)
        {
            var children = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ParentExecutionQueueItemId.HasValue
                    && frontier.Contains(x.ParentExecutionQueueItemId.Value)).ToArrayAsync(ct);
            if (children.Any(x => !visited.Add(x.Id)))
                throw new InvalidOperationException("El plan conserva una cadena de tareas circular.");
            tasks.AddRange(children);
            frontier = children.Select(x => x.Id).ToArray();
        }
        var causeIds = tasks.Where(x => x.EntityType != nameof(AccessRemediationTask)).Select(x => x.Id).ToArray();
        var origins = await db.Set<AccessRemediationTaskOrigin>().Where(x => causeIds.Contains(x.ExecutionQueueItemId)).ToArrayAsync(ct);
        var linkedIds = origins.Select(x => x.AccessRemediationTaskId).Distinct().ToArray();
        var sharedIds = await db.Set<AccessRemediationTaskOrigin>().Where(x => linkedIds.Contains(x.AccessRemediationTaskId)
            && !causeIds.Contains(x.ExecutionQueueItemId)).Select(x => x.AccessRemediationTaskId).Distinct().ToArrayAsync(ct);
        var ownedIds = linkedIds.Except(sharedIds).ToArray();
        var ownedTasks = await db.AccessRemediationTasks.Where(x => ownedIds.Contains(x.Id)
            && x.Status != AccessRemediationStatuses.Executed && x.Status != AccessRemediationStatuses.VerificationPending
            && x.Status != AccessRemediationStatuses.Verified && x.Status != AccessRemediationStatuses.Closed
            && x.Status != AccessRemediationStatuses.Cancelled && x.Status != AccessRemediationStatuses.Rejected).ToArrayAsync(ct);
        var linkedQueueIds = linkedIds.Length == 0 ? [] : await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && linkedIds.Contains(x.EntityId.Value))
            .Select(x => x.Id).ToArrayAsync(ct);
        // La dependencia se enumera sin bloquear rangos de la cola. Cada reserva relevante
        // se vuelve a leer por su PK dentro de la transacción: conserva el control Running
        // y el bloqueo de esa fila, sin retener el heartbeat del trabajo de cancelación.
        var linkedQueues = new List<ExecutionQueueItem>();
        foreach (var queueId in linkedQueueIds)
        {
            var linkedQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId, ct);
            await db.Entry(linkedQueue).ReloadAsync(ct);
            linkedQueues.Add(linkedQueue);
        }
        var ownedQueues = linkedQueues.Where(x => ownedIds.Contains(x.EntityId ?? 0)).ToArray();
        tasks = tasks.Concat(ownedQueues).DistinctBy(x => x.Id)
            .Where(x => x.EntityType != nameof(AccessRemediationTask) || ownedIds.Contains(x.EntityId ?? 0)).ToList();
        if (tasks.Any(x => x.Status == ExecutionQueueStatuses.Running)
            || await db.AccessRemediationTasks.AnyAsync(x => linkedIds.Contains(x.Id) && x.Status == AccessRemediationStatuses.Running, ct)
            || linkedQueues.Any(x => x.Status == ExecutionQueueStatuses.Running))
            throw new InvalidOperationException("Una transición del plan está ejecutándose. Espere su resultado antes de cancelar.");
        // La evidencia histórica queda retenida; una tarea compartida sólo conserva sus otras causas operativas.
        foreach (var origin in origins)
        {
            origin.IsDeleted = true;
            origin.DeletedAt = now;
        }
        foreach (var task in tasks.Where(x => x.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)))
        {
            task.Status = ExecutionQueueStatuses.Cancelled;
            task.CancelRequested = true;
            task.CancelRequestedAt = now;
            task.CancelReason = reason;
            task.FinishedAt = now;
        }
        foreach (var task in ownedTasks)
        {
            task.Status = AccessRemediationStatuses.Cancelled;
            task.Comment = "Se canceló la programación que originó esta tarea de acceso.";
        }
        await db.SaveChangesAsync(ct);
    }
}
