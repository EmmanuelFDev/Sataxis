using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationCampaignRunProgressResult?> GetRunProgressAsync(Guid runId,CancellationToken cancellationToken=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationCampaignRunProgressResult?>(_db,async ct=>
        {
            using var budget=ReportReadBudget.Begin();
            var accessible=await FindAccessibleSummaryRunAsync(runId,ct,executionModeOnly:true);
            if(accessible is null) return null;
            var(run,campaign)=accessible.Value;
            var(queueItemId,progress)=await ReadRunLiveProgressAsync(run,ct);
            var summary=(await ProjectRunSummaryAsync(run,campaign.PublicId,campaign.Name,campaign.Code,ct)) with
            {
                CampaignDeleted=campaign.IsDeleted,ExecutionQueueItemId=queueItemId,
                PendingOperations=await EntityPendingOperationSummaryQuery.ForEntityAsync(_db,
                    nameof(CertificationCampaignRun),run.Id,run.PublicId,[],ct)
            };
            return new(summary,progress);
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private async Task<(Guid? QueueItemId,CertificationCampaignRunLiveProgress? Progress)> ReadRunLiveProgressAsync(
        CertificationCampaignRun run,CancellationToken cancellationToken)
    {
        var queueItemId = await ResolveRecordedCertificationQueueItemIdAsync(run.Id, cancellationToken)
            ?? await ResolveLegacyCertificationQueueItemIdAsync(run, cancellationToken);
        CertificationCampaignRunLiveProgress? progress = null;

        if (queueItemId.HasValue)
        {
            var queueItem = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.PublicId == queueItemId.Value)
                .Select(item => new
                {
                    item.Status,
                    item.ProgressPercent,
                    item.ProgressCurrent,
                    item.ProgressTotal,
                    item.ProgressMessage,
                    item.LastProgressAt,
                    item.PauseRequested,
                    item.CancelRequested,
                    item.ErrorMessage
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (queueItem is not null)
            {
                var overall = ExecutionQueueOverallSummaryFactory.Create(
                    queueItem.Status,
                    queueItem.ProgressPercent,
                    queueItem.ProgressCurrent,
                    queueItem.ProgressTotal,
                    queueItem.ProgressMessage,
                    children: null);
                progress = new CertificationCampaignRunLiveProgress(
                    queueItemId.Value,
                    overall.Status,
                    overall.IsTerminal,
                    overall.ProgressPercent,
                    overall.ProgressCurrent,
                    overall.ProgressTotal,
                    overall.ProgressMessage,
                    ExecutionQueuePublicSerialization.SanitizeText(queueItem.ErrorMessage),
                    queueItem.LastProgressAt, queueItem.PauseRequested, queueItem.CancelRequested);
            }
        }

        return (queueItemId,progress);
    }
}
