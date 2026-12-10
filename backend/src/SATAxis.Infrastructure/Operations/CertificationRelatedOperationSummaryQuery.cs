using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class CertificationRelatedOperationSummaryQuery
{
    internal static bool Supports(string type) => type is nameof(CertificationCampaign) or nameof(CertificationCampaignRun)
        or nameof(AccessDeviation) or nameof(AccessPolicyException) or nameof(SoDRule) or nameof(ReportDefinition)
        or nameof(ReportRun) or nameof(ScheduledJob);

    private sealed record RunQueueReference(Guid? ExecutionQueueItemPublicId);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        if (owners.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var ids = owners.Keys.ToArray();
        var itemTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(CertificationItem));
        var deviationTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(AccessDeviation));
        var exceptionTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(AccessPolicyException));
        var reportTasks = RelatedOperationSummaryQuery.TasksForSubjects(db, nameof(ReportRun));
        var subjects = owners.Select(owner => new RelatedOperationSubject(owner.Key, type, owner.Key, owner.Value,
            type switch { nameof(CertificationCampaign) => "Campaña", nameof(CertificationCampaignRun) => "Ejecución",
                nameof(AccessDeviation) => "Desvío", nameof(AccessPolicyException) => "Excepción", nameof(ScheduledJob) => "Proceso", _ => "Reporte" }, "")).ToList();
        if (type is nameof(CertificationCampaign) or nameof(CertificationCampaignRun))
        {
            var items = db.CertificationItems.IgnoreQueryFilters().AsNoTracking()
                .Where(item => type == nameof(CertificationCampaign) ? ids.Contains(item.CertificationCampaignId) : ids.Contains(item.CertificationCampaignRunId));
            subjects.AddRange(await items.Where(item => itemTasks.Any(task => task.EntityId == item.Id))
                .Select(item => new RelatedOperationSubject(
                type == nameof(CertificationCampaign) ? item.CertificationCampaignId : item.CertificationCampaignRunId,
                nameof(CertificationItem), item.Id, item.PublicId, "Acceso", item.AccessDisplayName)).ToArrayAsync(ct));
            subjects.AddRange(await (from deviation in db.AccessDeviations.IgnoreQueryFilters().AsNoTracking()
                join item in items on deviation.CertificationItemId equals item.Id
                where deviationTasks.Any(task => task.EntityId == deviation.Id)
                select new RelatedOperationSubject(type == nameof(CertificationCampaign) ? item.CertificationCampaignId : item.CertificationCampaignRunId,
                    nameof(AccessDeviation), deviation.Id, deviation.PublicId, "Desvío", "Desvío " + deviation.DeviationNumber)).ToArrayAsync(ct));
            if (type == nameof(CertificationCampaign))
                subjects.AddRange(await db.AccessDeviations.IgnoreQueryFilters().AsNoTracking()
                    .Where(item => item.CertificationCampaignId.HasValue && ids.Contains(item.CertificationCampaignId.Value)
                        && deviationTasks.Any(task => task.EntityId == item.Id))
                    .Select(item => new RelatedOperationSubject(item.CertificationCampaignId!.Value, nameof(AccessDeviation), item.Id,
                        item.PublicId, "Desvío", "Desvío " + item.DeviationNumber)).ToArrayAsync(ct));
            subjects.AddRange(await (from exception in db.AccessPolicyExceptions.IgnoreQueryFilters().AsNoTracking()
                join item in items on exception.CertificationItemId equals item.Id
                where exceptionTasks.Any(task => task.EntityId == exception.Id)
                select new RelatedOperationSubject(type == nameof(CertificationCampaign) ? item.CertificationCampaignId : item.CertificationCampaignRunId,
                    nameof(AccessPolicyException), exception.Id, exception.PublicId, "Excepción", "Excepción de acceso")).ToArrayAsync(ct));
            if (type == nameof(CertificationCampaign))
                subjects.AddRange(await db.AccessPolicyExceptions.IgnoreQueryFilters().AsNoTracking()
                    .Where(item => item.CertificationCampaignId.HasValue && ids.Contains(item.CertificationCampaignId.Value)
                        && exceptionTasks.Any(task => task.EntityId == item.Id))
                    .Select(item => new RelatedOperationSubject(item.CertificationCampaignId!.Value, nameof(AccessPolicyException), item.Id,
                        item.PublicId, "Excepción", "Excepción de acceso")).ToArrayAsync(ct));
            var runs = db.CertificationCampaignRuns.IgnoreQueryFilters().AsNoTracking()
                .Where(run => type == nameof(CertificationCampaign) ? ids.Contains(run.CertificationCampaignId) : ids.Contains(run.Id));
            subjects.AddRange(await (from report in db.ReportRuns.IgnoreQueryFilters().AsNoTracking()
                join run in runs on report.CertificationRunPublicId equals run.PublicId
                where reportTasks.Any(task => task.EntityId == report.Id)
                select new RelatedOperationSubject(type == nameof(CertificationCampaign) ? run.CertificationCampaignId : run.Id,
                    nameof(ReportRun), report.Id, report.PublicId, "Reporte", "Reporte " + report.RunNumber + " · Ejecución " + run.RunNumber)).ToArrayAsync(ct));
            await AddRunEventSubjectsAsync(db, type, runs, subjects, ct);
        }
        if (type == nameof(AccessDeviation))
        {
            // La decisión bloquea el caso completo, aunque conserve como origen una detección histórica.
            subjects.AddRange(await (from owner in db.AccessDeviations.IgnoreQueryFilters().AsNoTracking()
                join detection in db.AccessDeviations.IgnoreQueryFilters() on owner.AccessDeviationCaseId equals detection.AccessDeviationCaseId
                join task in ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters() on detection.Id equals task.EntityId
                where ids.Contains(owner.Id) && owner.AccessDeviationCaseId.HasValue && owner.Id != detection.Id
                    && !detection.IsDeleted && !task.IsDeleted && task.EntityType == nameof(AccessDeviation)
                    && task.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                    && (task.OperationType == ExecutionOperationTypes.AcceptRisk || task.OperationType == ExecutionOperationTypes.MarkFalsePositive
                        || task.OperationType == ExecutionOperationTypes.Grant || task.OperationType == ExecutionOperationTypes.Revoke)
                select new RelatedOperationSubject(owner.Id, nameof(AccessDeviation), detection.Id,
                    detection.PublicId, "Desvío", "Desvío " + detection.DeviationNumber)
                    { OnlyTaskId = task.Id, CanManageFromContext = true }).ToArrayAsync(ct));
            subjects.AddRange(await (from exception in db.AccessPolicyExceptions.IgnoreQueryFilters().AsNoTracking()
                join deviation in db.AccessDeviations.IgnoreQueryFilters() on exception.AccessDeviationId equals deviation.Id
                from owner in db.AccessDeviations.IgnoreQueryFilters().Where(owner => ids.Contains(owner.Id)
                    && (owner.Id == deviation.Id || owner.AccessDeviationCaseId.HasValue && owner.AccessDeviationCaseId == deviation.AccessDeviationCaseId))
                where exceptionTasks.Any(task => task.EntityId == exception.Id)
                select new RelatedOperationSubject(owner.Id, nameof(AccessPolicyException), exception.Id,
                    exception.PublicId, "Excepción", "Excepción de acceso")).ToArrayAsync(ct));
        }
        if (type == nameof(AccessPolicyException))
        {
            var expiration = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
                .Where(item => !item.IsDeleted && item.EntityId.HasValue && ids.Contains(item.EntityId.Value)
                    && item.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && item.JobType == ExecutionQueueTypes.AccessModelReconciliation)
                .Select(item => new { item.Id, item.EntityId, item.EntityType }).ToArrayAsync(ct);
            foreach (var task in expiration)
                subjects.Add(new(task.EntityId!.Value, task.EntityType, task.EntityId.Value, owners[task.EntityId.Value],
                    "Vencimiento de Excepción", "Conciliación por vencimiento") { OnlyTaskId = task.Id });
        }
        if (type == nameof(ReportDefinition))
            subjects.AddRange(await db.ReportRuns.IgnoreQueryFilters().AsNoTracking()
                .Where(run => run.ReportDefinitionId.HasValue && ids.Contains(run.ReportDefinitionId.Value)
                    && reportTasks.Any(task => task.EntityId == run.Id))
                .Select(run => new RelatedOperationSubject(run.ReportDefinitionId!.Value, nameof(ReportRun), run.Id,
                    run.PublicId, "Reporte", "Reporte " + run.RunNumber)).ToArrayAsync(ct));
        var visible = await RelatedOperationSummaryQuery.LoadAsync(db, type, subjects, ct, includeOperationalJobs: true,
            includeFailedOperationalJobs: type == nameof(ScheduledJob));
        if (type != nameof(ScheduledJob)) return visible;
        var scheduledRuns = await ScheduledRunPendingOperationSummaryQuery.ForJobsAsync(db, owners, ct);
        return owners.Keys.ToDictionary(id => id,
            id => RelatedOperationSummaryQuery.Combine(visible.GetValueOrDefault(id) ?? [], scheduledRuns.GetValueOrDefault(id)));
    }
}
