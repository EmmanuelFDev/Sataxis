import {
  CAMPAIGN_PENDING_EXECUTION_STATUS,
  CAMPAIGN_STATUS_CONFIG,
  CERTIFICATION_CAMPAIGN_STATUSES,
  type CampaignDisplayStatus,
  type CampaignRow,
} from '../certificationProcessModel';

type CampaignStatusSource = Pick<CampaignRow, 'status' | 'activeRunId' | 'activeRunProgress'>;

export function hasStartedLiveCertificationExecution(campaign: CampaignStatusSource | undefined): boolean {
  const progress = campaign?.activeRunProgress;
  return Boolean(
    campaign?.activeRunId
      && progress
      && !progress.isTerminal
      && (progress.status === 'Running' || progress.status === 'Paused')
  );
}

export function resolveCampaignDisplayStatus(
  campaign: CampaignStatusSource,
  launchPending = false,
): CampaignDisplayStatus {
  if (launchPending) return CAMPAIGN_PENDING_EXECUTION_STATUS;

  const progress = campaign.activeRunProgress;
  if (progress && !progress.isTerminal) {
    if (!hasStartedLiveCertificationExecution(campaign)) {
      return CAMPAIGN_PENDING_EXECUTION_STATUS;
    }
    return progress.status === 'Paused'
      ? CERTIFICATION_CAMPAIGN_STATUSES.Paused
      : CERTIFICATION_CAMPAIGN_STATUSES.Running;
  }

  return campaign.activeRunId ? CERTIFICATION_CAMPAIGN_STATUSES.Running : campaign.status;
}

export function campaignDisplayStatusLabel(status: CampaignDisplayStatus): string {
  return status === CAMPAIGN_PENDING_EXECUTION_STATUS
    ? 'En espera'
    : CAMPAIGN_STATUS_CONFIG[status].label;
}
