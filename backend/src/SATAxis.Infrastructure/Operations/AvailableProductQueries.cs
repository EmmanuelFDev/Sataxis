using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class AvailableProductQueries
{
    internal static IQueryable<TEntity> Apply<TEntity>(IQueryable<TEntity> query) where TEntity : class =>
        query switch
        {
            IQueryable<AuditLog> audits => (IQueryable<TEntity>)(object)Audit(audits),
            IQueryable<ActionGovernancePolicy> policies => (IQueryable<TEntity>)(object)Policies(policies),
            IQueryable<AccessReconciliationRun> runs => (IQueryable<TEntity>)(object)runs.Where(run =>
                run.SecurityMatrixId == null && run.SecurityMatrixVersionId == null),
            IQueryable<AccessReconciliationResult> results => (IQueryable<TEntity>)(object)results.Where(result =>
                result.SecurityMatrixRowId == null && result.AccessReconciliationRun != null
                && result.AccessReconciliationRun.SecurityMatrixId == null
                && result.AccessReconciliationRun.SecurityMatrixVersionId == null),
            IQueryable<ReportDefinition> reports => (IQueryable<TEntity>)(object)reports.Where(report =>
                !ReportSourcePermissions.UnavailableReportCodes.Contains(report.Code)),
            IQueryable<ScheduledJob> jobs => (IQueryable<TEntity>)(object)jobs.Where(job =>
                job.JobType != "Report" || !ReportSourcePermissions.UnavailableReportCodes.Contains(job.Code)),
            _ => query
        };

    internal static IQueryable<ApprovalWorkflow> Approvals(IQueryable<ApprovalWorkflow> query, SataxisDbContext db) =>
        query.Where(workflow =>
            (workflow.SourceType != "Model" || !db.ExecutionQueueItems.IgnoreQueryFilters().Any(item =>
                item.PublicId == workflow.SourceId && UnavailableModelResources.EntityTypes.Contains(item.EntityType)))
            && (workflow.SourceType != ModelChangeApprovalGate.RequestSource || !db.ModelChangeRequests.IgnoreQueryFilters().Any(request =>
                request.PublicId == workflow.SourceId && UnavailableModelResources.EntityTypes.Contains(request.EntityType))));

    internal static IQueryable<ExecutionQueueItem> Queue(IQueryable<ExecutionQueueItem> query, SataxisDbContext db) =>
        query.Where(item => !UnavailableModelResources.EntityTypes.Contains(item.EntityType)
            && (item.EntityType != nameof(ReportRun) || !db.ReportRuns.IgnoreQueryFilters().Any(report =>
                report.Id == item.EntityId && ReportSourcePermissions.UnavailableReportCodes.Contains(report.ReportCode))));

    internal static IQueryable<AuditLog> Audit(IQueryable<AuditLog> query) =>
        query.Where(log => !UnavailableModelResources.EntityTypes.Contains(log.TargetEntityType));

    internal static IQueryable<ActionGovernancePolicy> Policies(IQueryable<ActionGovernancePolicy> query) =>
        query.Where(policy => !UnavailableModelResources.EntityTypes.Contains(policy.EntityType));
}
