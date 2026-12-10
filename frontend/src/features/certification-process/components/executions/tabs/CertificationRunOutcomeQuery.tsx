import { CertificationRunOutcomeSummary } from '@/features/campaigns/components/CertificationRunOutcomeSummary';
import type { EntityId } from '@/shared/entityId';
import type { CertificationEvidenceSourceDto, CertificationRunOverviewCountsDto } from '../../../domain/certificationExecution.types';
import { useCertificationRunIncidentGroupsQuery } from '../../../hooks/useCertificationRunIncidentGroupsQuery';

export function CertificationRunOutcomeQuery({ runId, overview, evidenceSources, onOpenIncidents }: {
  runId: EntityId; overview: CertificationRunOverviewCountsDto; onOpenIncidents: () => void;
  evidenceSources: CertificationEvidenceSourceDto[];
}) {
  const { query } = useCertificationRunIncidentGroupsQuery(runId);
  return <CertificationRunOutcomeSummary overview={overview} incidentCount={overview.incidentCount}
    evidenceSources={evidenceSources} connectorIncidentCounts={query.data?.connectorIncidentCounts ?? undefined}
    onOpenIncidents={onOpenIncidents} loading={query.isPending} error={query.error?.message}
    onRetry={() => { void query.refetch(); }} />;
}
