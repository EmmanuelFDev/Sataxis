using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class DeviationDecisionNotice
{
    internal static async Task CaptureAsync(SataxisDbContext db, AccessDeviation deviation, string? operation,
        CancellationToken ct, long? taskId = null, long? previousAssignee = null, ModelChangeRequest? request = null)
    {
        if (NotificationPublicationScope.IsSuppressed) return;
        // La necesidad de Cuenta ya conserva su intervención y cierre causal propios.
        if (await ExecutionQueueDependencyQuery.ReadCommitted(db).AnyAsync(x => x.EntityType == nameof(AccessDeviation)
            && x.EntityId == deviation.Id && x.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && x.RequestSource == FormalLogicalAccountCause.RegistrationSource, ct)) return;
        var recipients = await IndependentProcessNotice.DestinationRecipientsAsync(db, deviation.BusinessApplicationId, deviation.ConnectorId, ct);
        if (previousAssignee.HasValue && previousAssignee != deviation.AssignedSysUserId)
            CatalogResponsibilityNotice.Merge(recipients, new() { [previousAssignee.Value] = "Responsable anterior del Desvío" });
        if (deviation.AssignedSysUserId.HasValue)
            CatalogResponsibilityNotice.Merge(recipients, new() { [deviation.AssignedSysUserId.Value] = "Responsable del Desvío" });
        if (operation is not null)
        {
            await FormalCatalogNotice.CaptureAsync(db, deviation, [operation], [], ct, taskId, contextualRecipients: recipients, request: request);
            return;
        }
        if (db.CurrentActorId.HasValue) CatalogResponsibilityNotice.Merge(recipients, new() { [db.CurrentActorId.Value] = "Solicitante de la revisión del Desvío" });
        var id = Guid.NewGuid();
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence { SourceType = CatalogModelNotice.SourceType,
            SourceId = id, EventKey = CatalogModelNotice.Key(id), Kind = CatalogModelNotice.Kind, OccurredAt = DateTimeOffset.UtcNow,
            ResourceType = nameof(AccessDeviation), ResourceId = deviation.PublicId, Reference = deviation.DeviationNumber,
            Title = SATAxis.Application.Notifications.NotificationEventTitles.Suffix(previousAssignee.HasValue && previousAssignee != deviation.AssignedSysUserId
                ? "Revisión de Desvío de Acceso reasignada" : "Desvío de Acceso enviado a revisión",
                ": " + SATAxis.Application.Notifications.NotificationEventTitles.Text(deviation.DeviationNumber, 120)),
            Summary = deviation.DeviationNumber + ". Se actualizó la gestión de su revisión. No ejecuta ni verifica accesos físicos.",
            PermissionModule = "access-deviations", Severity = "Information" }, recipients.Keys, "Participante de la revisión", ct, recipients);
        await db.SaveChangesAsync(ct);
    }
}
