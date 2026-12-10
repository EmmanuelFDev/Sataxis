using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private static void ApplyRecoveredRemediationOutcome(ExecutionQueueItem item,
        CompleteExecutionQueueItemRequest outcome, DateTimeOffset now, DateTimeOffset retryAt)
    {
        if (outcome.Success)
        {
            item.ResultJson = ExecutionQueueCompletionCheckpoint.Create(item.PublicId, item.JobType, item.EntityType,
                item.EntityId, item.PayloadJson, outcome).Write(item.ResultJson);
            RecoverPendingCompletion(item, now, retryAt);
            return;
        }
        var retry = !outcome.Success && outcome.Retryable && item.Attempts < item.MaxAttempts
            && AccessRemediationExecutionPolicy.CanRetryAutomatically(AccessRemediationStatuses.Failed, outcome.ResultJson);
        item.Status = outcome.Success ? ExecutionQueueStatuses.Completed : retry ? ExecutionQueueStatuses.Retry : ExecutionQueueStatuses.Failed;
        item.ResultJson = PreserveWorkerCheckpointState(item.ResultJson, NormalizeJson(outcome.ResultJson));
        item.ErrorMessage = outcome.ErrorMessage;
        item.FinishedAt = retry ? null : now;
        if (retry) item.AvailableAt = retryAt;
        item.ProgressMessage = outcome.Success ? "Resultado verificado conservado tras perder la reserva"
            : retry ? "Reserva perdida; reintento idempotente programado"
            : "Reserva perdida; verificar el estado externo antes de repetir";
        if (outcome.Success) item.ProgressPercent = 100;
    }

    private async Task<CompleteExecutionQueueItemRequest?> PreserveRemediationOutcomeDuringControlAsync(
        ExecutionQueueItem item, CompleteExecutionQueueItemRequest request, CancellationToken cancellationToken,
        bool leaseLost = false)
    {
        if ((!leaseLost && !item.CancelRequested && !item.PauseRequested && request.ErrorCode != "EXECUTION_CONTROL_REQUESTED")
            || item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution
                or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)) return null;
        var taskId = ResolveAccessRemediationTaskId(item);
        var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        var newerExecution = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(x =>
            !x.IsDeleted && x.Id > item.Id && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == taskId,
            cancellationToken);
        if (task is not null && !newerExecution && task.Status == AccessRemediationStatuses.Verified && !task.IsDryRunOnly)
            return new(true, task.ResultSummary);
        if (leaseLost && task is not null && !newerExecution && task.Status == AccessRemediationStatuses.Failed)
            return new(false, task.ResultSummary, task.ErrorMessage,
                Retryable: AccessRemediationExecutionPolicy.CanRetryAutomatically(task.Status, task.ResultSummary));

        // No presentar como cancelación segura una escritura enviada o una fase desconocida.
        // La tarea persistida conserva la evidencia incluso si el dispatcher recibió el control al terminar.
        var result = task is not null && !newerExecution && !string.IsNullOrWhiteSpace(task.ResultSummary)
            ? task.ResultSummary : request.ResultJson;
        if (leaseLost && (task is null || newerExecution || task.Status == AccessRemediationStatuses.Running))
            result = JsonSerializer.Serialize(new { externalMutationStarted = true, phase = "ReservaPerdida",
                previousResult = result, message = "El proceso terminó sin confirmar la fase final del intento." });

        if (leaseLost && task is not null && !newerExecution)
        {
            var type = await _db.Connectors.AsNoTracking().Where(x => x.Id == task.ConnectorId)
                .Select(x => x.TechnicalConnection.Type).SingleOrDefaultAsync(cancellationToken);
            var frozen = FrozenIdempotentReplayEvidence.CreateForLostLease(item, task, type, result);
            if (frozen is not null)
            {
                // Cola y tarea se guardan juntas, con sus RowVersion. No reemplazar
                // cambios locales pendientes ni una versión diferente a la leída.
                var current = _db.AccessRemediationTasks.Local.SingleOrDefault(x => x.Id == task.Id);
                if (current is null)
                {
                    _db.AccessRemediationTasks.Attach(task);
                    current = task;
                }
                if (_db.Entry(current).State == EntityState.Unchanged && current.RowVersion.SequenceEqual(task.RowVersion))
                {
                    current.ResultSummary = frozen.TaskResult;
                    if (item.Attempts < item.MaxAttempts) current.Status = AccessRemediationStatuses.PendingExecution;
                    return new(false, frozen.QueueResult,
                        "La reserva se perdió sin confirmar el resultado externo. La propuesta registrada permite repetir de forma idempotente.",
                        Retryable: true, ErrorCode: "ACCESS_REMEDIATION_IDEMPOTENT_LEASE_RECOVERY",
                        UserAction: "El Worker revalidará la operación y sus aprobaciones antes de repetirla.");
                }
            }
        }
        if (!AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, result)) return null;
        return new(false, result,
            task is not null && !newerExecution && !string.IsNullOrWhiteSpace(task.ErrorMessage)
                ? task.ErrorMessage : "La operación pudo modificar la plataforma; requiere verificar el estado real antes de continuar.",
            Retryable: false, ErrorCode: "ACCESS_REMEDIATION_CONTROL_AFTER_PLATFORM",
            UserAction: "Verifique el estado externo; la solicitud de control no deshace una modificación enviada.");
    }
}
