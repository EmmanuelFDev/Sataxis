using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using static SATAxis.Infrastructure.Operations.NotificationEventResources;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationEventSummaryQuery
{
    private async Task<NotificationEventSummaryDto> ExecutionAsync(NotificationOccurrence source, ExecutionQueueItem item,
        string resource, NotificationResourceLinkDto? primary, List<NotificationEventFactDto> facts, CancellationToken ct)
    {
        var operation = ExecutionOperation(item);
        var currentResult = item.FinishedAt == source.OccurredAt ? item.ResultJson : "{}";
        if (source.ResourceType == nameof(CertificationCampaignRun) && source.ResourceId.HasValue)
        {
            var run = await db.CertificationCampaignRuns.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.ResourceId, ct);
            if (run is not null)
            {
                resource = Name(await ResourceAsync(nameof(CertificationCampaign), run.CertificationCampaignId, ct));
                AddFact(facts, "Ejecución", run.RunNumber);
            }
        }
        else if (source.ResourceType == nameof(ConnectorRun) && source.ResourceId.HasValue)
        {
            var run = await db.ConnectorRuns.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.ResourceId, ct);
            if (run is not null)
            {
                var connector = await ResourceAsync(nameof(Connector), run.ConnectorId, ct);
                resource = Name(connector); primary = Link(connector);
                AddFact(facts, "Captura", run.RunNumber);
            }
        }
        else if (source.ResourceType == nameof(ReportRun) && source.ResourceId.HasValue)
        {
            var report = await ReportRunMetadataQuery.Select(db.ReportRuns.IgnoreQueryFilters().AsNoTracking())
                .SingleOrDefaultAsync(x => x.PublicId == source.ResourceId, ct);
            if (report is not null)
            {
                resource = ReadText(report.FiltersJson, "customReportName") ?? report.ReportCode;
                primary = NotificationResourceState.CanNavigate(db, report)
                    && NotificationAccessPolicy.CanView(roles, "report-executions")
                    ? new("reportRun", report.PublicId, "Exportación " + report.RunNumber)
                    : null;
                AddFact(facts, "Ejecución", report.RunNumber);
                facts.Add(new("Fecha", source.OccurredAt.ToString("O", CultureInfo.InvariantCulture), "DateTime"));
            }
        }
        if (item.JobType == ExecutionQueueTypes.ConnectorRead && resource.Length == 0)
        {
            var connectorId = ReadGuid(item.PayloadJson, "connectorId");
            var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == connectorId, ct);
            resource = Name(connector); primary = Link(connector);
        }
        if (source.EventKey.StartsWith("connectorrun:", StringComparison.Ordinal)) AddFact(facts, "Captura", source.Reference);
        // No usar las cifras de un resultado posterior al evento original.
        using var result = Parse(currentResult);
        if (TestDataQueueJobTypes.All.Contains(item.JobType))
        {
            resource = TestDataSetName(item, result.RootElement);
            AddPositiveCount(facts, "Identidades", ModelChangeReviewProjection.Property(result.RootElement, "people"));
            AddPositiveCount(facts, "Aplicaciones", ModelChangeReviewProjection.Property(result.RootElement, "businessApplications"));
            AddPositiveCount(facts, "Plataformas técnicas", ModelChangeReviewProjection.Property(result.RootElement, "technicalPlatforms"));
            return new(operation, resource, facts, primary);
        }
        AddPositiveCount(facts, "Elementos", ModelChangeReviewProjection.Property(result.RootElement, "totalItems"));
        return new(operation, resource, facts.Take(3).ToArray(), primary);
    }

    internal static string ExecutionOperation(ExecutionQueueItem item) => item.JobType switch
    {
        ExecutionQueueTypes.ConnectorRead => "Sincronizar Conector",
        ExecutionQueueTypes.ReportGeneration => "Generar reporte",
        ExecutionQueueTypes.AccessRemediationObservation => "Verificar cambio de acceso",
        ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission
            => "Ejecutar cambio de acceso",
        CertificationCampaignQueueJobTypes.RemediateRun => "Remediar certificación en lote",
        _ when item.JobType == ExecutionQueueTypes.CertificationCampaign || CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
            => "Ejecutar certificación",
        _ => ExecutionQueueOperationLabels.Resolve(item.JobType, item.OperationType, item.EntityType, item.PayloadJson) ?? "Ejecutar proceso"
    };

    internal static string TestDataSetName(ExecutionQueueItem item, JsonElement result)
    {
        var name = Text(result, "setName");
        return name.Length > 0 ? name : ReadText(item.PayloadJson, "setIdentifier") ?? "";
    }
}
