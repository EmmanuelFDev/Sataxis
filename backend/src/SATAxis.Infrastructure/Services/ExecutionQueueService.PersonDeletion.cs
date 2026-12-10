using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<bool> DeferPersonDeletionAsync(ExecutionQueueItem item, CompleteExecutionQueueItemRequest request, CancellationToken ct)
    {
        if (!request.Success || !PersonDeletionProgress.IsDependencyWait(item.JobType, request.ResultJson)
            || item.CancelRequested || item.PauseRequested) return false;
        var result = JsonSerializer.Deserialize<PersonDeletionProgress>(request.ResultJson)!;
        var definition = PersonDeletionDefinition.Read(item.PayloadJson);
        if (item.EntityType != nameof(Person) || item.OperationType != ExecutionOperationTypes.Delete
            || definition is null || definition.PersonId != item.EntityId || result.PendingAccessTaskIds.Length == 0)
            throw new InvalidOperationException("La espera no corresponde a la eliminación de esta Identidad.");
        var ids = definition.Accounts.Select(x => x.Id).ToArray();
        if (await _db.AccessRemediationTasks.IgnoreQueryFilters().CountAsync(x => !x.IsDeleted
                && result.PendingAccessTaskIds.Contains(x.Id) && x.PersonId == item.EntityId && x.AccountId.HasValue && ids.Contains(x.AccountId.Value), ct)
            != result.PendingAccessTaskIds.Distinct().Count())
            throw new InvalidOperationException("La espera contiene tareas ajenas a las Cuentas de la eliminación.");
        var now = DateTimeOffset.UtcNow;
        item.Status = ExecutionQueueStatuses.Queued;
        item.FinishedAt = null;
        item.LockedUntil = null;
        item.LockedByWorkerName = "";
        item.ErrorMessage = "";
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ModelDependencyPending;
        item.WaitingForResource = "retiros de Cuentas de la Identidad";
        item.ProgressMessage = result.Message;
        item.ResultJson = PreserveWorkerCheckpointState(item.ResultJson, request.ResultJson);
        item.AvailableAt = now;
        item.LastProgressAt = now;
        await AddLogAsync(item.Id, "Information", result.Message, "{}", ct);
        RecordProgressNotification(item);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<bool> WaitForPersonDeletionAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        if (!PersonDeletionProgress.IsDependencyWait(item.JobType, item.ResultJson)) return false;
        var result = JsonSerializer.Deserialize<PersonDeletionProgress>(item.ResultJson)!;
        var tasks = await _db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
            .Where(x => result.PendingAccessTaskIds.Contains(x.Id) && !x.IsDeleted).Select(x => x.Status).ToArrayAsync(ct);
        // Un fallo vuelve al ejecutor para informar la incidencia y permitir su recuperación.
        if (tasks.Length != result.PendingAccessTaskIds.Length || tasks.Any(x => x is AccessRemediationStatuses.Failed
                or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Cancelled)) return false;
        return tasks.Any(x => x != AccessRemediationStatuses.Verified);
    }

    private async Task<bool> IsPersonDeletionRetirementChildAsync(ExecutionQueueItem child, ExecutionQueueItem parent, CancellationToken ct)
    {
        if (!PersonDeletionProgress.IsDependencyWait(parent.JobType, parent.ResultJson)
            || parent.EntityType != nameof(Person) || parent.OperationType != ExecutionOperationTypes.Delete
            || child.EntityType != nameof(AccessRemediationTask) || !child.EntityId.HasValue
            || child.JobType is not (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.AccessRemediationObservation)) return false;
        var waiting = JsonSerializer.Deserialize<PersonDeletionProgress>(parent.ResultJson)!;
        var definition = PersonDeletionDefinition.Read(parent.PayloadJson);
        if (definition is null || definition.PersonId != parent.EntityId || !waiting.PendingAccessTaskIds.Contains(child.EntityId.Value)) return false;
        var recipients = definition.Recipients.Select(x => x.Id).ToArray();
        return await _db.AccessRemediationTasks.AsNoTracking().AnyAsync(x => x.Id == child.EntityId && !x.IsDeleted
            && x.PersonId == parent.EntityId && x.ApplicationConnectorAccountRecipientId.HasValue
            && recipients.Contains(x.ApplicationConnectorAccountRecipientId.Value), ct);
    }
}
