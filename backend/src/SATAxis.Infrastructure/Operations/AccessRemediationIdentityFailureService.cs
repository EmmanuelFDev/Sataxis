using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class AccessRemediationIdentityFailureService(SataxisDbContext db)
{
    public async Task<bool> FailKnownUnresolvedIdentityAsync(ExecutionQueueItem item, CancellationToken cancellationToken)
    {
        if (item.JobType != ExecutionQueueTypes.AccessRemediationExecution || !item.EntityId.HasValue
            || item.Attempts > 0 || BypassCachedFailure(item.PayloadJson))
            return false;

        var task = await db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == item.EntityId && !x.IsDeleted, cancellationToken);
        if (task is null || task.RemediationType == "GovernedAccountResolveOrLink" || task.IsDryRunOnly
            || task.Status != AccessRemediationStatuses.PendingExecution || !task.AccountTechnicalConnectionId.HasValue)
            return false;
        if (task.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
            && item.RequestSource is "ApplicationConnectorAccountRecipientSynchronization"
                or ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource)
            return false;

        var relation = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == task.AccountTechnicalConnectionId && !x.IsDeleted
                && x.LastOperationStatus == "IdentityResolutionBlocked"
                && x.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Verified
                && x.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified, cancellationToken);
        if (relation is null) return false;

        var failureCode = AccessRemediationFailureCodes.ForIdentity(relation.ResolutionStatus);
        var cause = failureCode switch
        {
            AccessRemediationFailureCodes.IdentityNotFound => "La última consulta no encontró la Cuenta externa dentro del alcance del Conector.",
            AccessRemediationFailureCodes.IdentityQueryFailed => "La última consulta de identidad externa falló técnicamente; no demuestra que la Cuenta no exista.",
            AccessRemediationFailureCodes.IdentityConflict => "La vinculación de identidad externa tiene un conflicto.",
            AccessRemediationFailureCodes.IdentityRecreated => "La identidad externa cambió; no se reemplazará automáticamente la vinculación anterior.",
            AccessRemediationFailureCodes.IdentityConfigurationMissing => "La vinculación externa sigue sin resolverse; revise su configuración.",
            _ => "La identidad externa no quedó verificada de forma inequívoca."
        };
        var message = cause + " No se realizó una nueva consulta ni una modificación externa en este trabajo. Corrija la causa y reintente manualmente.";
        var resultJson = JsonSerializer.Serialize(new
        {
            failureCode,
            externalMutationStarted = false,
            phase = "AntesDePlataforma",
            resolutionStatus = relation.ResolutionStatus,
            observedAt = relation.LastReconciledAt,
            message
        });
        item.Status = ExecutionQueueStatuses.Failed;
        item.FinishedAt = DateTimeOffset.UtcNow;
        item.LockedUntil = null;
        item.LockedByWorkerName = string.Empty;
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingForResource = string.Empty;
        item.WaitingReasonCode = string.Empty;
        item.PausedAt = null;
        item.ProgressPercent = 0;
        item.ProgressCurrent = 0;
        item.LastProgressAt = item.FinishedAt;
        item.ProgressMessage = message;
        item.ErrorMessage = message;
        item.ResultJson = resultJson;
        task.Status = AccessRemediationStatuses.Failed;
        task.ErrorMessage = message;
        task.ResultSummary = resultJson;
        db.Set<ExecutionQueueItemLog>().Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = item.Id,
            Level = "Error",
            Message = message,
            DetailsJson = resultJson
        });
        // No se inventa un intento de plataforma ni se reactiva al cambiar la evidencia local.
        // El claim guarda tarea, trabajo y log en su transacción existente.
        return true;
    }

    private static bool BypassCachedFailure(string payloadJson)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            return payload.RootElement.ValueKind == JsonValueKind.Object
                && ((payload.RootElement.TryGetProperty("isDryRun", out var dryRun) && dryRun.ValueKind == JsonValueKind.True)
                    || (payload.RootElement.TryGetProperty("manualRetry", out var retry) && retry.ValueKind == JsonValueKind.True));
        }
        catch (JsonException) { return false; }
    }
}
