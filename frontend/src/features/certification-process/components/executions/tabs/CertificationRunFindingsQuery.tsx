import { CertificationRunFindingsView } from '@/features/campaigns/components/CertificationRunFindingsTable';
import { CriticalDeviationsEmptyState } from '@/features/campaigns/components/CampaignRunSummary';
import type { EntityId } from '@/shared/entityId';
import type { CertificationCampaignRunSummaryDto, CertificationRunOverviewCountsDto } from '../../../domain/certificationExecution.types';
import { useCertificationRunFindingsQuery } from '../../../hooks/useCertificationRunFindingsQuery';

export function CertificationRunFindingsQuery({ runId, status, overview, ianaTimeZone, onRefresh }: {
  runId: EntityId; status: CertificationCampaignRunSummaryDto['status'];
  overview: Pick<CertificationRunOverviewCountsDto, 'evaluatedAccesses' | 'notEvaluableAccesses'>;
  ianaTimeZone: string; onRefresh?: () => void;
}) {
  const { query, table } = useCertificationRunFindingsQuery(runId);
  if (query.isSuccess && query.data.unfilteredTotal === 0) return <CriticalDeviationsEmptyState tabPanel
    evaluationFailed={status === 'Failed'} noEvidence={status === 'NoEvidence' || overview.evaluatedAccesses === 0 && overview.notEvaluableAccesses > 0}
    notEvaluable={overview.notEvaluableAccesses} />;
  return <CertificationRunFindingsView runId={runId} ianaTimeZone={ianaTimeZone} table={table} tabPanel
    loading={query.isFetching} error={query.error?.message} onRetry={() => void query.refetch()}
    onRefresh={() => { void query.refetch(); onRefresh?.(); }} />;
}
