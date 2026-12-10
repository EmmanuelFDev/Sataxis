using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private static CompleteExecutionQueueItemRequest? ReadCompletion(ExecutionQueueItem item)
        => ExecutionQueueCompletionCheckpoint.Read(item.ResultJson, item.PublicId, item.JobType,
            item.EntityType, item.EntityId, item.PayloadJson);

    private async Task<ExecutionQueueItemDto?> StoreCompletionAsync(long id, string worker,
        CompleteExecutionQueueItemRequest request, CancellationToken ct)
    {
        async Task<ExecutionQueueItemDto?> StoreAsync(CancellationToken token)
        {
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, token);
            if (item is null) return null;
            await _db.Entry(item).ReloadAsync(token);
            if (IsCompletionAlreadyFinalized(item)) return ToDto(item);
            if (!request.Success || HasExecutionFailure(request) || item.Status != ExecutionQueueStatuses.Running) return null;
            EnsureWorkerOwns(item, worker);
            if (!item.LockedUntil.HasValue || item.LockedUntil <= DateTimeOffset.UtcNow
                || request.ExpectedAttempt.HasValue && request.ExpectedAttempt != item.Attempts)
                throw new ExecutionQueueLeaseLostException(item.Id, worker, item.LockedByWorkerName);
            if (ReadCompletion(item) is not null) return null;
            if (ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson))
                throw new InvalidOperationException(ExecutionQueueCompletionCheckpoint.InvalidScopeMessage);
            if (ExecutionQueueDependencyWait.IsPending(item.JobType, request.ResultJson)) return null;
            if ((item.CancelRequested || item.PauseRequested)
                && (item.JobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission
                    || SATAxis.Application.Certification.CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)))
            {
                // Success no acredita por sí solo un efecto anterior a la orden de control.
                // Conservar la cancelación/pausa segura si el negocio no confirmó su resultado.
                var confirmed = await PreserveRemediationOutcomeDuringControlAsync(item, request, token)
                    ?? await PreserveCertificationOutcomeDuringControlAsync(item, request, token);
                if (confirmed is not { Success: true }) return null;
            }
            var checkpoint = ExecutionQueueCompletionCheckpoint.Create(item.PublicId, item.JobType, item.EntityType,
                item.EntityId, item.PayloadJson, request);
            item.ResultJson = checkpoint.Write(item.ResultJson);
            item.ProgressMessage = "Resultado registrado; cierre pendiente.";
            item.ProgressPercent = Math.Max(item.ProgressPercent, 95);
            item.LastProgressAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(token);
            return null;
        }
        return _db.Database.IsRelational()
            ? await SataxisEfTransaction.ExecuteAsync(_db, StoreAsync, ct, IsolationLevel.ReadCommitted)
            : await StoreAsync(ct);
    }

    private static void RecoverPendingCompletion(ExecutionQueueItem item, DateTimeOffset now, DateTimeOffset retryAt)
    {
        var valid = ReadCompletion(item) is not null;
        item.Status = valid && item.Attempts < item.MaxAttempts ? ExecutionQueueStatuses.Retry : ExecutionQueueStatuses.Failed;
        item.AvailableAt = retryAt;
        item.FinishedAt = now;
        item.CancelRequested = false;
        item.PauseRequested = false;
        item.ProgressMessage = "Resultado registrado; cierre pendiente de recuperación.";
        item.ErrorMessage = valid ? "El Worker perdió la reserva después de registrar el resultado. Reintentar continúa sólo el cierre."
            : ExecutionQueueCompletionCheckpoint.InvalidScopeMessage;
    }

    private static bool IsCompletionAlreadyFinalized(ExecutionQueueItem item)
        => item.JobType == ExecutionQueueTypes.AccessRemediationExecution
            && item.Status is (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            || item.JobType == ExecutionQueueTypes.AccessRemediationObservation
                && item.RequestSource is ("ExternalOutcomeRecovery" or "ManualFailureRecovery")
                && item.Status == ExecutionQueueStatuses.Completed;

    private async Task<ExecutionQueueItemDto?> DeferCompletionAsync(long id, string worker,
        RegistrationReservationException error, CancellationToken ct)
        => await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == id && !x.IsDeleted, token);
            await _db.Entry(item).ReloadAsync(token);
            EnsureWorkerOwns(item, worker);
            if (ReadCompletion(item) is null) throw error;
            var settings = await GetSettingsAsync(token);
            var delay = settings.Queues.FirstOrDefault(x => x.QueueName == item.QueueName)?.RetryDelaySeconds ?? 120;
            var now = DateTimeOffset.UtcNow;
            item.ResultJson = PreserveWorkerCheckpointState(item.ResultJson, JsonSerializer.Serialize(new
            {
                errorCode = "EXECUTION_QUEUE_COMPLETION_PENDING", retryable = true,
                message = "El resultado está registrado. Falta completar su cierre por una reserva temporal.",
                diagnostic = error.Message, resource = error.Resource
            }));
            item.Status = item.Attempts < item.MaxAttempts ? ExecutionQueueStatuses.Retry : ExecutionQueueStatuses.Failed;
            item.AvailableAt = now.AddSeconds(Math.Max(1, delay));
            item.FinishedAt = now;
            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            item.ErrorMessage = "El resultado está registrado; el cierre sigue pendiente. Reintentar continúa sólo ese cierre.";
            item.ProgressMessage = item.Status == ExecutionQueueStatuses.Retry
                ? "Resultado registrado; cierre pendiente de reintento." : "Resultado registrado; reintente el cierre pendiente.";
            item.LastProgressAt = now;
            // El ejecutor ya terminó. Una orden tardía no cancela ni deshace ese resultado.
            item.CancelRequested = false;
            item.PauseRequested = false;
            await UpdateAccessChangeSnapshotAsync(item.Id, SnapshotStatusForQueueStatus(item.Status), null, token);
            await AddLogAsync(item.Id, "Warning", item.ErrorMessage, item.ResultJson, token);
            await _db.SaveChangesAsync(token);
            return ToDto(item);
        }, ct, IsolationLevel.ReadCommitted);

    // Compatibilidad operativa con el fallo anterior: el acceso ya está verificado
    // y el intento sólo perdió la continuación local por la reserva de registro.
    private static bool IsVerifiedCompletionCandidate(ExecutionQueueItem item, AccessRemediationTask? task)
    {
        if (ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson)
            || task is not { Status: AccessRemediationStatuses.Verified, IsDryRunOnly: false, VerifiedAt: not null }
            || item.EntityType != nameof(AccessRemediationTask) || item.EntityId != task.Id
            || item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            || item.Status != ExecutionQueueStatuses.Failed || !item.FinishedAt.HasValue) return false;
        try
        {
            using var document = JsonDocument.Parse(item.ResultJson);
            if (!document.RootElement.TryGetProperty("errorCode", out var code)
                || code.GetString() != "REGISTRATION_RESERVATION_TIMEOUT") return false;
        }
        catch (JsonException) { return false; }
        return true;
    }

    private static CompleteExecutionQueueItemRequest? VerifiedCompletion(ExecutionQueueItem item,
        AccessRemediationTask? task, AutomatedRemediationRun? run)
        => !IsVerifiedCompletionCandidate(item, task) || run is null || run.IsDryRun
            || run.Status != AccessRemediationStatuses.Verified || run.AccessRemediationTaskId != task!.Id
            || !run.ExecutedAt.HasValue || run.ExecutedAt < item.CreatedAt || run.ExecutedAt > item.FinishedAt
            ? null : new(true, JsonSerializer.Serialize(
                new AutomatedRemediationResultDto(run.Id, false, run.Status, run.ResultJson, run.ErrorMessage)));

    private async Task<CompleteExecutionQueueItemRequest?> ReadVerifiedCompletionAsync(
        ExecutionQueueItem item, AccessRemediationTask? task, CancellationToken ct)
    {
        if (ReadCompletion(item) is { } saved) return saved;
        if (!IsVerifiedCompletionCandidate(item, task)) return null;
        var finishedAt = item.FinishedAt!.Value;
        var run = await _db.AutomatedRemediationRuns.AsNoTracking().Where(x => x.AccessRemediationTaskId == task!.Id
                && !x.IsDryRun && x.Status == AccessRemediationStatuses.Verified
                && x.ExecutedAt >= item.CreatedAt && x.ExecutedAt <= finishedAt)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return VerifiedCompletion(item, task, run);
    }
}
