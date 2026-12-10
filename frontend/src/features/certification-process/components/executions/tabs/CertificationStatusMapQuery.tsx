import { Button } from '@/components/ui/button';
import {
  CertificationCurrentStatusMap,
  CertificationCurrentStatusMapSkeleton,
} from '@/features/campaigns/components/CertificationRunOutcomeSummary';
import type { CertificationPersonResult } from '@/features/campaigns/domain/campaignTypes';
import type { EntityId } from '@/shared/entityId';
import { useCertificationStatusMapQuery } from '../../../hooks/useCertificationStatusMapQuery';

export function CertificationStatusMapQuery({ runId, onPersonSelect }: {
  runId: EntityId;
  onPersonSelect?: (person: CertificationPersonResult) => void;
}) {
  const { query, changePage } = useCertificationStatusMapQuery(runId);
  if (query.isPending) return <CertificationCurrentStatusMapSkeleton />;
  if (query.isError) return <div role="alert" className="text-xs text-secondary-color">
    <p>{query.error.message}</p><Button variant="outline" onClick={() => { void query.refetch(); }}>Reintentar</Button>
  </div>;
  const data = query.data;
  return <CertificationCurrentStatusMap personResults={data.items} onPersonSelect={onPersonSelect} remote={{
    page: data.page, pageSize: data.pageSize, total: data.totalCount,
    maximumDeviationCount: data.maximumDeviationCount ?? 0, loading: query.isFetching, onPageChange: changePage,
  }} />;
}
