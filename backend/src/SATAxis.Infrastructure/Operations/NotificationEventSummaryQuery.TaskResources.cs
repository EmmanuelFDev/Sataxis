using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationEventSummaryQuery
{
    internal async Task<NotificationContextDto> EnrichRequestResourceAsync(NotificationContextDto context,
        ModelChangeRequest request, ModelChangeSnapshot snapshot, CancellationToken ct)
    {
        var source = new NotificationOccurrence { SourceType = ModelChangeApprovalGate.RequestSource,
            SourceId = request.PublicId, OccurredAt = request.CreatedAt };
        var summary = await ModelAsync(source, ModelNoticeInput.FromRequest(request, snapshot), null, ct);
        return context with
        {
            Resource = string.IsNullOrWhiteSpace(summary.Resource) ? context.Resource : summary.Resource,
            ResourceType = TaskResourceType(request.EntityType, summary.PrimaryResource),
            PrimaryResource = summary.PrimaryResource
        };
    }

    // La misma resolución funcional que los avisos, sin elegir un recurso relacionado por su posición.
    internal async Task<NotificationContextDto> EnrichTaskResourceAsync(
        NotificationContextDto context, ExecutionQueueItem item, CancellationToken ct,
        AccessChangeEntitySnapshot? snapshot = null)
    {
        snapshot ??= await db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id && !x.IsDeleted, ct);
        var source = new NotificationOccurrence
        {
            SourceType = GovernedExecutionQueueJobTypes.Contains(item.JobType) ? "Model" : "Execution",
            SourceId = item.PublicId,
            OccurredAt = item.FinishedAt ?? item.CreatedAt
        };
        var reportTask = item.JobType == ExecutionQueueTypes.ReportGeneration;
        if (reportTask)
        {
            var reportId = NotificationEventResources.ReadGuid(item.PayloadJson, "reportId")
                ?? NotificationEventResources.ReadGuid(item.ResultJson, "id");
            var reports = db.ReportRuns.IgnoreQueryFilters().AsNoTracking();
            reports = reportId.HasValue ? reports.Where(x => x.PublicId == reportId)
                : item.EntityType == nameof(ReportRun) && item.EntityId.HasValue
                    ? reports.Where(x => x.Id == item.EntityId)
                    : reports.Where(x => x.ExportQueueItemPublicId == item.PublicId);
            source.ResourceType = nameof(ReportRun);
            source.ResourceId = await reports.Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
        }
        var summary = reportTask
            ? await ExecutionAsync(source, item, "", null, [], ct)
            : await ModelAsync(source, ModelNoticeInput.FromJob(item, snapshot), null, ct);
        return context with
        {
            Resource = string.IsNullOrWhiteSpace(summary.Resource)
                ? reportTask ? "Exportación no disponible" : context.Resource : summary.Resource,
            ResourceType = reportTask ? "Ejecución del reporte" : TaskResourceType(item.EntityType, summary.PrimaryResource),
            PrimaryResource = summary.PrimaryResource
        };
    }

    private static string TaskResourceType(string entityType, NotificationResourceLinkDto? resource)
    {
        if (entityType.StartsWith("AgileExpiration:", StringComparison.Ordinal))
            entityType = entityType["AgileExpiration:".Length..];
        var principalType = entityType switch
        {
            nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment)
                or nameof(PersonAgileRoleAssignment) or nameof(AccessPolicyException) => nameof(Person),
            nameof(PositionLaborRole) => nameof(Position),
            nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole) => nameof(OrganizationUnit),
            nameof(AgileStructureRoleConfiguration) => nameof(AgileRole),
            nameof(BusinessApplicationConnector) => nameof(BusinessApplication),
            _ => entityType
        };
        return resource?.Kind switch
        {
            "certificationRun" => "Ejecución de certificación",
            "connectorRun" => "Ejecución del Conector",
            "reportRun" => "Ejecución del reporte",
            "certificationCampaign" => "Campaña de certificación",
            _ => NotificationResourceLinkQuery.CatalogTarget(principalType)?.Label
                ?? ModelBusinessActionCatalog.All.FirstOrDefault(x => x.EntityType == principalType)?.EntityLabel
                ?? "Recurso"
        };
    }
}
