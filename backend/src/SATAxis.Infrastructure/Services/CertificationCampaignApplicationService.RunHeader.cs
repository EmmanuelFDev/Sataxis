using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationCampaignRunHeaderResult?> GetRunHeaderAsync(Guid runId,CancellationToken cancellationToken=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationCampaignRunHeaderResult?>(_db,async ct=>
        {
            using var budget=ReportReadBudget.Begin();
            var overview=await ReadRunOverviewCountsSqlAsync(runId,ct);
            if(overview is null) return null;
            var accessible=await FindAccessibleSummaryRunAsync(runId,ct);
            if(accessible is null) return null;
            var(run,campaign)=accessible.Value;
            var summary=await ProjectRunDetailSummaryAsync(run,campaign,ct);
            summary=summary with { PendingOperations=await EntityPendingOperationSummaryQuery.ForEntityAsync(_db,
                nameof(CertificationCampaignRun),run.Id,run.PublicId,[],ct) };
            var evidencePackage=await _db.CertificationEvidencePackages.AsNoTracking()
                .Where(package=>package.CertificationCampaignRunId==run.Id).OrderByDescending(package=>package.GeneratedAt)
                .FirstOrDefaultAsync(ct);
            return new(summary,overview,await CertificationScopeSelectionSummaryBuilder.ReadAsync(run.ScopeSnapshotJson,_scopeResolver,ct),
                Deserialize<object>(CertificationScopeSnapshotProjector.ToPublicJson(run.ScopeSnapshotJson)),
                await ReadRunEvidenceSourceViewsAsync(run,ct),CertificationEvidencePackageViewProjector.Project(evidencePackage),
                await ReadRunFindingSeveritiesAsync(run.Id,ct));
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private async Task<CertificationCampaignRunSummary> ProjectRunDetailSummaryAsync(CertificationCampaignRun run,
        CertificationCampaign? campaign,CancellationToken ct)
    {
        var retryOfRunId=run.RetryOfCertificationCampaignRunId.HasValue
            ?await _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
                .Where(item=>item.Id==run.RetryOfCertificationCampaignRunId.Value).Select(item=>(Guid?)item.PublicId).FirstOrDefaultAsync(ct)
            :null;
        var grants = await ReadCertificationGrantsAsync(ct);
        var actor=_currentSysUser.SysUserPublicId.HasValue
            ?await _db.SysUsers.AsNoTracking().Where(item=>item.PublicId==_currentSysUser.SysUserPublicId.Value&&item.IsActive&&!item.IsDeleted)
                .Select(item=>new {item.PersonId}).FirstOrDefaultAsync(ct)
            :null;
        var canVerify=string.Equals(run.Status,CertificationCampaignRunStatuses.PendingVerification,StringComparison.Ordinal)
            &&actor is not null&&await ApprovalWorkflowCapacity.HasActiveIdentityAsync(_db,actor.PersonId,ct)
            && grants.Contains(CertificationCampaignRunPermissions.Verify)
            && (grants.Contains(CertificationCampaignRunPermissions.VerifyOtherVerifiers) || actor.PersonId.HasValue && actor.PersonId == run.OwnerPersonIdSnapshot);
        var queueItemId=await ResolveRecordedCertificationQueueItemIdAsync(run.Id,ct)
            ??await ResolveLegacyCertificationQueueItemIdAsync(run,ct);
        var latestRetryQueueItemId=await ResolveLatestRetryQueueItemIdAsync(run.PublicId,ct);
        return (await ProjectRunSummaryAsync(run,campaign?.PublicId??Guid.Empty,campaign?.Name??"Campaña",campaign?.Code??string.Empty,ct)) with
        { RetryOfRunId=retryOfRunId,CampaignDeleted=campaign?.IsDeleted==true,CanVerify=canVerify,
            ExecutionQueueItemId=queueItemId,LatestRetryQueueItemId=latestRetryQueueItemId };
    }

    private async Task<(CertificationCampaignRun Run,CertificationCampaign Campaign)?> FindAccessibleSummaryRunAsync(
        Guid runId,CancellationToken ct,bool executionModeOnly=false)
    {
        var header=await FindReadRunHeaderAsync(runId,ct);
        if(header is null) return null;
        // Autorizar con escalares antes de leer metadatos y no transferir el borrador
        // ni las reglas completas de la Campaña para mostrar su código/nombre.
        using var budget=ReportReadBudget.Begin();
        var row=await(from run in _db.CertificationCampaignRuns.AsNoTracking()
            join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                on run.CertificationCampaignId equals campaign.Id
            where run.Id==header.Id
            select new {Run=new CertificationCampaignRun
            {
                Id=run.Id,PublicId=run.PublicId,RowVersion=run.RowVersion,
                CertificationCampaignId=run.CertificationCampaignId,OwnerPersonIdSnapshot=run.OwnerPersonIdSnapshot,
                CompanyIdSnapshot=run.CompanyIdSnapshot,
                ScheduledOccurrenceAt=run.ScheduledOccurrenceAt,RecurrenceRevision=run.RecurrenceRevision,
                SystemTimeZoneIdSnapshot=run.SystemTimeZoneIdSnapshot,RunNumber=run.RunNumber,Status=run.Status,
                StartedAt=run.StartedAt,FinishedAt=run.FinishedAt,VerifiedAt=run.VerifiedAt,
                VerificationComment=run.VerificationComment,TotalItems=run.TotalItems,EvaluatedCount=run.EvaluatedCount,
                NotEvaluableCount=run.NotEvaluableCount,CompliantCount=run.CompliantCount,MissingCount=run.MissingCount,
                ExcessCount=run.ExcessCount,OrphanCount=run.OrphanCount,ForbiddenCount=run.ForbiddenCount,
                RemediationCount=run.RemediationCount,EvidenceStatus=run.EvidenceStatus,
                AvailableEvidenceSourceCount=run.AvailableEvidenceSourceCount,UnavailableEvidenceSourceCount=run.UnavailableEvidenceSourceCount,
                EvidenceSourcesJson=executionModeOnly?"[]":run.EvidenceSourcesJson,RetryOfCertificationCampaignRunId=run.RetryOfCertificationCampaignRunId,
                EvaluationVersion=run.EvaluationVersion,SummaryJson=run.SummaryJson,ErrorMessage=run.ErrorMessage
            },Campaign=new CertificationCampaign {Id=campaign.Id,PublicId=campaign.PublicId,
                Name=campaign.Name,Code=campaign.Code,CompanyId=campaign.CompanyId,IsDeleted=campaign.IsDeleted}}).SingleOrDefaultAsync(ct);
        if(row is not null) row.Run.ScopeSnapshotJson=await ReadPublicRunScopeAsync(header.Id,ct,executionModeOnly);
        return row is null?null:(row.Run,row.Campaign);
    }

    private async Task<IReadOnlyList<CertificationEvidenceSourceView>> ReadRunEvidenceSourceViewsAsync(
        CertificationCampaignRun run,CancellationToken ct)
    {
        var sources=Deserialize<List<CertificationEvidenceSourceResult>>(run.EvidenceSourcesJson)??[];
        var ids=sources.Where(source=>source.RunId.HasValue).Select(source=>source.RunId!.Value).Distinct().ToArray();
        var capturedCounts=ids.Length==0?new Dictionary<Guid,CertificationEvidenceCaptureCounts>()
            :(await _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters().Where(item=>ids.Contains(item.PublicId))
                .Select(item=>new CertificationEvidenceCaptureCounts(item.PublicId,
                    _db.DetectedIdentities.AsNoTracking().Count(identity=>identity.ConnectorRunId==item.Id),
                    _db.DetectedAccounts.AsNoTracking().Where(account=>account.ConnectorRunId==item.Id)
                        .Select(account=>account.AccountId).Distinct().Count(),
                    _db.DetectedTechnicalAccesses.AsNoTracking().Count(access=>access.ConnectorRunId==item.Id)))
                .ToListAsync(ct)).ToDictionary(counts=>counts.ConnectorRunId);
        return CertificationEvidenceSourceViewProjector.Project(sources,capturedCounts);
    }
}
