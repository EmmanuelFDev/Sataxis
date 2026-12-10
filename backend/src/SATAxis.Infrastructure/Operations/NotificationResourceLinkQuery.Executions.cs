using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using static SATAxis.Infrastructure.Operations.NotificationEventResources;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationResourceLinkQuery
{
    private async Task AddExecutionResourcesAsync(ExecutionQueueItem item, NotificationOccurrence source, CancellationToken ct)
    {
        var frozen = source.ResourceType is nameof(CertificationCampaignRun) or nameof(ConnectorRun) or nameof(ReportRun)
            ? new NotificationEventResources(source.ResourceType, source.ResourceId) : null;
        var currentResult = item.FinishedAt == source.OccurredAt ? item.ResultJson : "{}";
        if (frozen?.ResourceType == nameof(ConnectorRun)) await AddConnectorRunAsync(frozen.ResourceId, ct);
        if (frozen?.ResourceType == nameof(ReportRun))
            await AddReportAsync(await ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking())
                .SingleOrDefaultAsync(x => x.PublicId == frozen.ResourceId, ct), ct);
        if (item.JobType == ExecutionQueueTypes.CertificationCampaign
            || CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
            || item.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
            await AddCertificationAsync(item, frozen, currentResult, ct);

        if (item.JobType == ExecutionQueueTypes.ConnectorRead)
        {
            var connectorId = ReadGuid(item.PayloadJson, "connectorId");
            Add(await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == connectorId, ct), "connector", "connectors", "Conector");
            if (frozen is null) await AddConnectorRunAsync(ReadGuid(currentResult, "runId"), ct);
        }
        if (item.JobType == ExecutionQueueTypes.ScheduledJob && item.EntityId.HasValue)
        {
            var job = await db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct);
            if (job is not null)
            {
                Add(job, "scheduledJob", "worker-operations", "Programación");
                var scheduledRunId = ReadLong(currentResult, "runId");
                var run = await db.ScheduledJobRuns.AsNoTracking().SingleOrDefaultAsync(x => x.ScheduledJobId == job.Id
                    && x.Id == scheduledRunId, ct);
                if (run is not null)
                {
                    var connectorId = ReadGuid(run.DetailsJson, "connectorId");
                    Add(await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == connectorId, ct), "connector", "connectors", "Conector");
                    await AddConnectorRunAsync(ReadGuid(run.DetailsJson, "connectorRunId"), ct);
                    await AddReportAsync(await ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking())
                        .SingleOrDefaultAsync(x => x.RunNumber == run.ResultMessage, ct), ct);
                }
            }
        }
        if (item.JobType == ExecutionQueueTypes.ReportGeneration)
        {
            var reportId = frozen is not null ? frozen.ResourceId : ReadGuid(item.PayloadJson, "reportId") ?? ReadGuid(currentResult, "id");
            var reports = ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking());
            var report = reportId.HasValue
                ? await reports.SingleOrDefaultAsync(x => x.PublicId == reportId, ct)
                : item.EntityType == nameof(ReportRun) && item.EntityId.HasValue
                    ? await reports.SingleOrDefaultAsync(x => x.Id == item.EntityId, ct)
                    : frozen is null ? await reports.SingleOrDefaultAsync(x => x.ExportQueueItemPublicId == item.PublicId, ct) : null;
            await AddReportAsync(report, ct);
        }
    }

    private async Task AddConnectorRunAsync(Guid? id, CancellationToken ct)
    {
        if (!id.HasValue || !NotificationAccessPolicy.CanView(roles, "connectors")) return;
        var row = await (from run in db.ConnectorRuns.IgnoreQueryFilters().AsNoTracking()
                         join connector in db.Connectors.AsNoTracking() on run.ConnectorId equals connector.Id
                         where run.PublicId == id
                         select new { Run = run, Connector = connector }).SingleOrDefaultAsync(ct);
        if (row is null) return;
        Add(row.Connector, "connector", "connectors", "Conector");
        Add(row.Run, "connectorRun", "connectors", "Captura " + row.Run.RunNumber, row.Connector.PublicId);
    }

    private async Task AddReportAsync(ReportRun? report, CancellationToken ct)
    {
        if (report is null) return;
        Add(report, "reportRun", "report-executions", "Exportación " + report.RunNumber);
        var definitionId = report.ReportDefinitionId ?? await db.ReportDefinitions.AsNoTracking()
            .Where(x => x.Code == report.ReportCode).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        await AddCatalogAsync(nameof(ReportDefinition), definitionId, ct);
        if (report.CertificationRunPublicId.HasValue)
            await AddCertificationRunAsync(report.CertificationRunPublicId, ct);
    }

    private async Task AddCertificationAsync(ExecutionQueueItem item, NotificationEventResources? frozen, string currentResult, CancellationToken ct)
    {
        if (frozen is not null)
        {
            if (frozen.ResourceId.HasValue) await AddCertificationRunAsync(frozen.ResourceId, ct);
            return;
        }
        var runId = ReadGuid(item.PayloadJson, "runId") ?? ReadGuid(currentResult, "id");
        if (!runId.HasValue && item.EntityType == nameof(CertificationCampaignRun))
            runId = await db.CertificationCampaignRuns.AsNoTracking().Where(x => x.Id == item.EntityId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
        if (!runId.HasValue)
        {
            // El inicio queda registrado aun cuando la evaluación falla y no llega a devolver resultado.
            var queueReference = item.PublicId.ToString("D");
            var events = await db.CertificationCampaignEvents.AsNoTracking()
                .Where(x => x.Stage == "EvaluationStarted" && x.CertificationCampaignRunId.HasValue && x.DetailsJson.Contains(queueReference))
                .Select(x => new { x.CertificationCampaignRunId, x.DetailsJson }).ToListAsync(ct);
            var ids = events.Where(x => ReadGuid(x.DetailsJson, "executionQueueItemPublicId") == item.PublicId)
                .Select(x => x.CertificationCampaignRunId!.Value).Distinct().ToArray();
            if (ids.Length == 1)
                runId = await db.CertificationCampaignRuns.AsNoTracking().Where(x => x.Id == ids[0]).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
        }
        if (runId.HasValue) await AddCertificationRunAsync(runId, ct);
        else if (item.EntityType == nameof(CertificationCampaign))
            await AddCampaignAsync(await db.CertificationCampaigns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct), ct);
    }

    private async Task AddCertificationRunAsync(Guid? id, CancellationToken ct)
    {
        var row = await (from run in db.CertificationCampaignRuns.AsNoTracking()
                         join campaign in db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters() on run.CertificationCampaignId equals campaign.Id
                         where !run.IsDeleted && run.PublicId == id
                         select new { Run = run, Campaign = campaign }).SingleOrDefaultAsync(ct);
        if (row is null || !NotificationAccessPolicy.CanView(roles, "certification-campaigns")
            || !await CanViewCampaignAsync(row.Campaign, ct, includeDeleted: true)) return;
        Add(row.Run, "certificationRun", "certification-campaigns", "Ejecución " + row.Run.RunNumber);
        await AddCampaignAsync(row.Campaign, ct);
    }

    private async Task AddCampaignAsync(CertificationCampaign? campaign, CancellationToken ct)
    {
        if (campaign is null || !NotificationAccessPolicy.CanView(roles, "certification-process")
            || !await CanViewCampaignAsync(campaign, ct)) return;
        var mode = ReadText(campaign.ScopeJson, "executionMode");
        if (mode is CertificationSchedulingPolicy.ScheduleOnce or CertificationSchedulingPolicy.Recurring)
            Add(campaign, "certificationCampaign", "certification-process", "Campaña " + campaign.Name);
    }

    private async Task<bool> CanViewCampaignAsync(CertificationCampaign campaign, CancellationToken ct, bool includeDeleted = false)
    {
        if (campaign.IsDeleted && !includeDeleted) return false;
        if (NotificationAccessPolicy.HasTaskPermission(roles, CertificationCampaignPermissions.ReadAcrossCompanies)) return true;
        var company = await (from user in db.SysUsers.AsNoTracking()
                             join person in db.Persons.AsNoTracking() on user.PersonId equals person.Id
                             where user.Id == userId && user.IsActive
                             select person.CompanyId).SingleOrDefaultAsync(ct);
        return company.HasValue && campaign.CompanyId == company;
    }

}
