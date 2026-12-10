using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class CatalogControlNotice
{
    internal const string RequestPrefix = "requestcontrol:";
    internal static bool IsRequestControl(NotificationOccurrence notice) => notice.Kind == CatalogModelNotice.ControlKind
        && notice.SourceType == "Model" && notice.ResourceType == nameof(ExecutionQueueItem) && notice.ResourceId == notice.SourceId
        && notice.EventKey.StartsWith(RequestPrefix + notice.SourceId.ToString("D") + ":control:", StringComparison.Ordinal);
    internal static bool Supports(string entityType) => CatalogModelNotice.ResourceTypes.Contains(entityType, StringComparer.Ordinal)
        || FormalCatalogNotice.EntityTypes.Contains(entityType, StringComparer.Ordinal);

    internal static async Task PublishAsync(SataxisDbContext db, ExecutionQueueItem root, ExecutionQueueItem controlled,
        NotificationOccurrence request, bool resume, CancellationToken ct)
    {
        if (await ConnectorProcessNotice.ControlAsync(db, root, request, resume, ct)) return;
        if (await IndependentProcessNotice.ControlAsync(db, root, controlled, request, resume, ct)) return;
        var completedKey = CatalogModelNotice.Key(root.PublicId);
        var completed = db.NotificationOccurrences.Local.Any(notice => notice.EventKey == completedKey)
            || await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey == completedKey, ct);
        if (completed && controlled.Id != root.Id) return;
        if (!completed && await FormalCatalogNotice.PublishControlAsync(db, root, controlled, request.SourceId, resume, ct)) return;
        // La solicitud o su cierre operativo se informan al solicitante. No leer
        // fichas de negocio ni reabrir una operación ya cerrada desde el control.
        var name = AccessTaskOperationLabels.Model(root.JobType, root.OperationType, root.EntityType);
        var recipients = root.RequestedBySysUserId.HasValue
            ? new Dictionary<long, string> { [root.RequestedBySysUserId.Value] = "Solicitante del cambio" } : [];
        await PublishFactAsync(db, root, controlled, request.SourceId, resume, nameof(ExecutionQueueItem), root.PublicId,
            name, recipients, ct, requestOnly: true);
    }

    internal static async Task PublishFactAsync(SataxisDbContext db, ExecutionQueueItem root, ExecutionQueueItem controlled,
        Guid commandId, bool resume, string resourceType, Guid resourceId, string name, IReadOnlyDictionary<long, string> recipients,
        CancellationToken ct, bool requestOnly = false, Guid? operationId = null)
    {
        var sourceId = operationId ?? root.PublicId;
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = $"{(requestOnly ? RequestPrefix : CatalogModelNotice.Prefix)}{sourceId:D}:control:{(resume ? "resume" : "pause")}:{commandId:D}",
            Kind = CatalogModelNotice.ControlKind, SourceType = requestOnly ? "Model" : CatalogModelNotice.SourceType, SourceId = sourceId,
            ExecutionId = controlled.PublicId, OccurredAt = DateTimeOffset.UtcNow,
            Title = resume ? "Trabajo del cambio: pausa retirada" : "Trabajo del cambio: pausado",
            Summary = resume ? $"{name}. Se retiró la pausa manual de un trabajo de este cambio. Continuará según su programación y disponibilidad."
                : $"{name}. Se confirmó la pausa manual de un trabajo de este cambio. Otros trabajos pueden seguir en curso; la pausa no revierte el cambio ni los efectos ya realizados.",
            Severity = "Information", PermissionModule = "access-change-tasks", ResourceType = resourceType,
            ResourceId = resourceId, Reference = name[..Math.Min(name.Length, 512)]
        }, recipients.Keys, "Participante del cambio", ct, recipients);
    }
}
