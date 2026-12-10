using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class DemoDataService
{
    private async Task<DemoDataStatusDto> WithOperationalStatusAsync(
        DemoDataStatusDto status, ExecutionQueueItem lastOperation, CancellationToken cancellationToken)
    {
        var active = ActiveQueueStatuses.Contains(lastOperation.Status, StringComparer.OrdinalIgnoreCase);
        var workerSettings = await _queue.GetSettingsAsync(cancellationToken);
        var importsEnabled = workerSettings.Queues.Any(x =>
            string.Equals(x.QueueName, ExecutionQueueNames.Imports, StringComparison.OrdinalIgnoreCase) && x.Enabled);
        var workerOnlineThreshold = DateTimeOffset.UtcNow.AddSeconds(-Math.Max(60, workerSettings.PollIntervalSeconds * 4));
        var workerOnline = await _db.WorkerNodes.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(x => !x.IsDeleted && x.LastHeartbeatAt >= workerOnlineThreshold, cancellationToken);
        var running = string.Equals(lastOperation.Status, ExecutionQueueStatuses.Running, StringComparison.OrdinalIgnoreCase);
        var retrying = string.Equals(lastOperation.Status, ExecutionQueueStatuses.Retry, StringComparison.OrdinalIgnoreCase);
        var waiting = active && !running;
        var blockedByQueue = waiting && !importsEnabled;
        var blockedByWorker = waiting && importsEnabled && !workerOnline;
        var claimStalledThreshold = DateTimeOffset.UtcNow.AddSeconds(-Math.Max(90, workerSettings.PollIntervalSeconds * 6));
        var blockedByClaimEngine = waiting
                                   && !retrying
                                   && importsEnabled
                                   && workerOnline
                                   && lastOperation.Attempts == 0
                                   && lastOperation.CreatedAt <= claimStalledThreshold;
        var runningHeartbeatThreshold = DateTimeOffset.UtcNow.AddSeconds(-Math.Max(60, workerSettings.PollIntervalSeconds * 4));
        var runningHeartbeatStale = running
                                    && (!lastOperation.LastHeartbeatAt.HasValue
                                        || lastOperation.LastHeartbeatAt.Value <= runningHeartbeatThreshold);
        var blocked = blockedByQueue || blockedByWorker || blockedByClaimEngine || runningHeartbeatStale;
        var totalAttempts = Math.Max(lastOperation.MaxAttempts, lastOperation.Attempts);
        var operationName = lastOperation.JobType switch
        {
            TestDataQueueJobTypes.Load => "load",
            TestDataQueueJobTypes.Activate => "activate",
            TestDataQueueJobTypes.Deactivate => "deactivate",
            TestDataQueueJobTypes.Remove => "remove",
            _ => string.Empty
        };

        return status with
        {
            Status = blocked
                ? "Blocked"
                : string.Equals(lastOperation.Status, ExecutionQueueStatuses.Paused, StringComparison.OrdinalIgnoreCase)
                    ? "Paused"
                    : retrying
                        ? "Retry"
                        : active
                            ? "Loading"
                            : string.Equals(lastOperation.Status, ExecutionQueueStatuses.Failed, StringComparison.OrdinalIgnoreCase)
                                ? "Failed"
                                : status.Status,
            ExecutionQueueItemId = lastOperation.PublicId,
            Operation = operationName,
            OperationStatus = lastOperation.Status,
            ProgressPercent = Math.Clamp(lastOperation.ProgressPercent, 0, 100),
            ProgressMessage = blockedByQueue
                ? "La cola Importaciones está deshabilitada. Actívela en Configuración → Worker y colas."
                : blockedByWorker
                    ? "SATAxisWorker no registra actividad reciente. Revise el servicio Windows."
                    : blockedByClaimEngine
                        ? "SATAxisWorker está online, pero todavía no tomó el trabajo."
                        : runningHeartbeatStale
                            ? "El trabajo dejó de informar actividad. El Worker lo recuperará de forma segura."
                            : retrying
                                ? $"Reintento {Math.Min(lastOperation.Attempts + 1, totalAttempts)}/{totalAttempts} programado."
                                : lastOperation.ProgressMessage ?? string.Empty,
            OperationError = blockedByQueue
                ? "El trabajo permanece en cola porque Importaciones está deshabilitada."
                : blockedByWorker
                    ? "No hay un nodo SATAxisWorker activo para procesar la operación."
                    : blockedByClaimEngine
                        ? "El motor de cola no tomó el trabajo dentro del tiempo esperado."
                        : runningHeartbeatStale
                            ? "El Worker propietario dejó de renovar la reserva del trabajo."
                            : lastOperation.ErrorMessage ?? string.Empty,
            Attempts = lastOperation.Attempts,
            MaxAttempts = totalAttempts,
            WorkerName = lastOperation.LockedByWorkerName,
            LastHeartbeatAt = lastOperation.LastHeartbeatAt,
            LastProgressAt = lastOperation.LastProgressAt,
            NextAttemptAt = retrying ? lastOperation.AvailableAt : null
        };
    }

}
