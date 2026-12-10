using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<bool> DeferLogicalAccountPreparationAsync(ExecutionQueueItem item,
        CompleteExecutionQueueItemRequest request, CancellationToken ct)
    {
        if (item.JobType != ExecutionQueueTypes.ResolveLogicalAccountRequirement || !request.Success
            || item.CancelRequested || item.PauseRequested) return false;
        var result = JsonSerializer.Deserialize<LogicalAccountAutomationResult>(request.ResultJson);
        if (result?.Outcome != LogicalAccountAutomationResult.WaitingForAccountApplication) return false;
        var personId = await ReadLogicalAccountPreparationPersonAsync(item, ct);
        var dependency = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleOrDefaultAsync(row => row.PublicId == result.ApprovalTaskId && !row.IsDeleted, ct);
        var personPlan = dependency is not null && dependency.EntityType == nameof(Person) && dependency.EntityId == personId
            && (dependency.OperationType == ExecutionOperationTypes.Delete
                || ApplicationConnectorAccountRecipientAccessService.IsAccountCreationPlan(dependency.PayloadJson));
        var accountChange = dependency is not null && dependency.EntityType == nameof(Account)
            && dependency.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && await _db.Accounts.IgnoreQueryFilters().AnyAsync(row => row.Id == dependency.EntityId && row.PersonId == personId, ct);
        if (personId is null || dependency is null || dependency.Id == item.Id || !personPlan && !accountChange)
            throw new InvalidOperationException("La preparación no conserva un cambio de Cuenta anterior de la misma Identidad.");

        var now = DateTimeOffset.UtcNow;
        // Esperar no autoriza reintentos de error adicionales. Attempts conserva cada reserva real.
        item.Status = ExecutionQueueStatuses.Queued;
        item.FinishedAt = null;
        item.LockedUntil = null;
        item.LockedByWorkerName = string.Empty;
        item.ErrorMessage = string.Empty;
        item.WaitingForExecutionQueueItemId = dependency.Id;
        item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ModelDependencyPending;
        item.WaitingForResource = "cambio de Cuenta anterior";
        item.ProgressMessage = result.Message;
        item.ProgressPercent = 0;
        item.ProgressCurrent = 0;
        item.ResultJson = PreserveWorkerCheckpointState(item.ResultJson, request.ResultJson);
        item.AvailableAt = now;
        item.LastProgressAt = now;
        await AddLogAsync(item.Id, "Information", result.Message, "{}", ct);
        RecordProgressNotification(item);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<(bool Blocked, bool Changed)> WaitForLogicalAccountPreparationAsync(
        ExecutionQueueItem item, DateTimeOffset now, CancellationToken ct)
    {
        if (item.JobType != ExecutionQueueTypes.ResolveLogicalAccountRequirement) return (false, false);
        if (item.WaitingReasonCode != ExecutionQueueWaitingReasonCodes.ModelDependencyPending
            || item.WaitingForExecutionQueueItemId is not long dependencyId)
        {
            var personId = await ReadLogicalAccountPreparationPersonAsync(item, ct);
            var pending = personId.HasValue
                ? await ApplicationConnectorAccountRecipientAccessService.ReadPendingAccountCreationAsync(_db, personId.Value, item.Id, ct)
                : null;
            if (pending is null || await LogicalAccountPreparationEndedAsync(item, now, ct)) return (false, false);
            // Consultar antes del claim: esperar otra propuesta no toma un intento
            // ni compite por la reserva global con la Cuenta que debe terminar.
            item.WaitingForExecutionQueueItemId = pending.Id;
            item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ModelDependencyPending;
            item.WaitingForResource = "cambio de Cuenta anterior";
            item.ProgressMessage = "En espera del cambio de Cuenta anterior; después se revalidará su necesidad.";
            item.LastProgressAt = now;
            return (true, true);
        }
        var dependency = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [dependencyId]).AsNoTracking()
            .SingleOrDefaultAsync(row => !row.IsDeleted, ct);
        if (dependency is not null && UnfinishedQueueStatuses.Contains(dependency.Status)
            && !await LogicalAccountPreparationEndedAsync(item, now, ct)) return (true, false);
        // El fin de la dependencia habilita una reevaluación, no la aplicación de su propuesta.
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingReasonCode = string.Empty;
        item.WaitingForResource = string.Empty;
        item.ProgressMessage = "Cambio de Cuenta anterior finalizado; pendiente de revalidar la preparación.";
        item.LastProgressAt = now;
        return (false, true);
    }

    private async Task<long?> ReadLogicalAccountPreparationPersonAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        if (item.OperationVersion != FormalLogicalAccountCause.Version) return null;
        if (item.RequestSource == ApplicationConnectorAccountRecipientAccessService.SynchronizationAccountRecoverySource)
            return await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [item.ParentExecutionQueueItemId ?? 0])
                .AsNoTracking().Where(row => !row.IsDeleted && row.EntityType == nameof(Person)
                    && row.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && row.RequestSource == ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource)
                .Select(row => row.EntityId).SingleOrDefaultAsync(ct);
        if (item.EntityType == nameof(AccessDeviation))
            return await _db.AccessDeviations.Where(row => row.Id == item.EntityId && !row.IsDeleted)
                .Select(row => row.PersonId).SingleOrDefaultAsync(ct);
        if (item.RequestSource != ScheduledLogicalAccountPreparation.Source) return null;
        using var payload = JsonDocument.Parse(item.PayloadJson);
        var originId = payload.RootElement.GetProperty("OriginId").GetInt64();
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [originId]).AsNoTracking()
            .SingleOrDefaultAsync(row => !row.IsDeleted && row.EntityType == item.EntityType && row.EntityId == item.EntityId, ct);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(origin?.ResultJson);
        return checkpoint?.PersonScopes.Count == 1 ? checkpoint.PersonScopes.Keys.Single() : null;
    }

    private async Task<bool> LogicalAccountPreparationEndedAsync(ExecutionQueueItem item, DateTimeOffset now, CancellationToken ct)
    {
        // Aunque venza una causa, la sincronización conserva su intención de consultar
        // la Cuenta. Debe esperar su disponibilidad antes de registrar esas consultas.
        if (item.RequestSource == ApplicationConnectorAccountRecipientAccessService.SynchronizationAccountRecoverySource) return false;
        using var payload = JsonDocument.Parse(item.PayloadJson);
        long originId;
        if (item.RequestSource == ScheduledLogicalAccountPreparation.Source)
            originId = payload.RootElement.GetProperty("OriginId").GetInt64();
        else if (item.EntityType == nameof(AccessDeviation))
        {
            var registrationId = payload.RootElement.GetProperty("registrationId").GetGuid();
            originId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(row => row.PublicId == registrationId && !row.IsDeleted
                    && row.RequestSource == FormalLogicalAccountCause.RegistrationSource)
                .Select(row => row.ParentExecutionQueueItemId ?? 0).SingleOrDefaultAsync(ct);
        }
        else return false;
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [originId]).AsNoTracking().SingleOrDefaultAsync(ct);
        if (origin is null || origin.IsDeleted || origin.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected) return true;
        // Sólo una baja o fin comprobado adelanta la revalidación. El handler conserva el resto de controles.
        return FormalLogicalAccountCause.ReadAssignmentType(origin) switch
        {
            nameof(PersonOrganizationalAssignment) => !await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .AnyAsync(row => row.Id == origin.EntityId && !row.IsDeleted && (!row.ValidTo.HasValue || row.ValidTo > now), ct),
            nameof(PersonAgileRoleAssignment) => !await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .AnyAsync(row => row.Id == origin.EntityId && !row.IsDeleted
                    && (!row.EndDate.HasValue || row.EndDate > now) && !row.RemovalCompletedAt.HasValue, ct),
            _ => false
        };
    }
}
