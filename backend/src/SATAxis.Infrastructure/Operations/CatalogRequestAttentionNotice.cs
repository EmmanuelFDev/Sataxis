using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class CatalogRequestAttentionNotice
{
    internal const string Prefix = "requestattention:";
    internal static bool IsNotice(NotificationOccurrence notice) => notice.Kind == CatalogModelNotice.AttentionKind
        && notice.SourceType == "Model" && notice.ResourceType == nameof(ExecutionQueueItem) && notice.ResourceId == notice.SourceId
        && notice.EventKey.StartsWith(Prefix + notice.SourceId.ToString("D") + ":attention:", StringComparison.Ordinal);

    // Productor retirado de atenciones de fallo. La lectura anterior se conserva.
    internal const string FinalPrefix = "requestresult:";
    internal static bool IsFinal(NotificationOccurrence notice) => notice.Kind == "ProcessResult"
        && notice.SourceType == "Model" && notice.ResourceType is nameof(ExecutionQueueItem) or nameof(ModelChangeRequest)
        && notice.ResourceId == notice.SourceId
        && notice.EventKey.StartsWith(FinalPrefix + notice.SourceId.ToString("D") + ":", StringComparison.Ordinal);

    internal static Task PublishFailureAsync(SataxisDbContext db, ModelChangeRequest request, int attempt, CancellationToken ct)
    {
        const string reason = "Solicitante del cambio";
        return new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = $"{FinalPrefix}{request.PublicId:D}:Failed:{attempt}", Kind = "ProcessResult", SourceType = "Model",
            SourceId = request.PublicId, ResourceType = nameof(ModelChangeRequest), ResourceId = request.PublicId,
            OccurredAt = DateTimeOffset.UtcNow, PermissionModule = "access-change-tasks",
            Reference = AccessTaskOperationLabels.Model(nameof(ModelChangeRequest), request.OperationType, request.EntityType),
            Title = "No se pudo aplicar el cambio", Severity = "Error",
            Summary = "Falló la aplicación en la API. La ficha conserva la propuesta y las aprobaciones obtenidas."
        }, [request.RequestedBySysUserId], reason, ct, new Dictionary<long, string> { [request.RequestedBySysUserId] = reason });
    }

    internal static async Task<bool> PublishAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (!CatalogControlNotice.Supports(task.EntityType) || !GovernedExecutionQueueJobTypes.Contains(task.JobType)
            || task.Status != ExecutionQueueStatuses.Failed) return false;
        if (await CatalogModelNotice.OwnsAppliedTaskAsync(db, task, ct)) return false;
        if (db.DeferOrganizationalResults)
        {
            db.DeferredOrganizationalResultTasks.Add(task.PublicId);
            return true;
        }
        var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, [], ct);
        if (scope.Pending || !await OperationFinalNotice.CanPublishAsync(db, task.PublicId, "Failed", false, ct)) return true;
        var recipients = task.RequestedBySysUserId.HasValue
            ? new Dictionary<long, string> { [task.RequestedBySysUserId.Value] = "Solicitante del cambio" } : [];
        var label = AccessTaskOperationLabels.Model(task.JobType, task.OperationType, task.EntityType);
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = $"{FinalPrefix}{task.PublicId:D}:Failed", Kind = "ProcessResult", SourceType = "Model",
            SourceId = task.PublicId, ExecutionId = task.PublicId, ResourceType = nameof(ExecutionQueueItem), ResourceId = task.PublicId,
            OccurredAt = DateTimeOffset.UtcNow, PermissionModule = "access-change-tasks", Reference = label,
            Title = "No se pudo completar " + label.ToLowerInvariant(), Severity = "Error",
            Summary = $"{label}. La operación terminó con errores sin una aplicación completa confirmada. Se conserva su evidencia y cualquier reserva de seguridad; este resultado no acredita una reversión ni efectos externos verificados."
        }, recipients.Keys, "Solicitante del cambio", ct, recipients);
        return true;
    }
}
