using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationRunInterruptionState
{
    public static bool Apply(CertificationCampaignRun run, CertificationCampaign campaign,
        string status, string message, DateTimeOffset now)
    {
        if (status is not (CertificationCampaignRunStatuses.Paused or CertificationCampaignRunStatuses.Cancelled or CertificationCampaignRunStatuses.Failed))
            throw new ArgumentOutOfRangeException(nameof(status));
        if (run.Status is not (CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused)) return false;

        var paused = status == CertificationCampaignRunStatuses.Paused;
        var failed = status == CertificationCampaignRunStatuses.Failed;
        var campaignStatus = paused ? CertificationCampaignStatuses.Paused
            : failed ? CertificationCampaignStatuses.Failed : CertificationCampaignStatuses.Cancelled;
        run.Status = status;
        run.FinishedAt = paused ? null : now;
        run.ErrorMessage = failed ? message : string.Empty;
        if (campaign.LastExecutedAt.HasValue && campaign.LastExecutedAt > run.StartedAt) return true;

        campaign.LastExecutionStatus = status;
        campaign.LastExecutionSummaryJson = JsonSerializer.Serialize(new
        {
            message,
            error = failed ? message : null,
            policyVersion = run.EvaluationVersion
        });
        if (run.TriggerSource == CertificationExecutionSources.ManualAdditional) return true;
        if (paused || !run.ScheduledOccurrenceAt.HasValue)
        {
            campaign.Status = campaignStatus;
            return true;
        }
        if (campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active && !campaign.NextOccurrenceAt.HasValue)
        {
            campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Completed;
            campaign.EndDate = run.FinishedAt;
            campaign.Status = campaignStatus;
        }
        else
        {
            campaign.Status = campaign.RecurrenceStatus switch
            {
                CertificationCampaignRecurrenceStatuses.Active => CertificationCampaignStatuses.Scheduled,
                CertificationCampaignRecurrenceStatuses.Paused => CertificationCampaignStatuses.Paused,
                CertificationCampaignRecurrenceStatuses.Cancelled => CertificationCampaignStatuses.Cancelled,
                _ => campaignStatus
            };
        }
        return true;
    }
}
