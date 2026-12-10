import { CertificationRunCoveragePanel, type CertificationRunCoveragePanelProps } from '@/features/campaigns/components/CertificationRunCoveragePanel';
import type { EntityId } from '@/shared/entityId';
import type { CertificationCoverageDimension } from '../../../domain/certificationExecution.types';
import { useCertificationRunCoverageQuery } from '../../../hooks/useCertificationRunCoverageQuery';

type Props = Pick<CertificationRunCoveragePanelProps, 'title' | 'subtitle' | 'displayMode' | 'itemLabel' | 'hideHeader'> & {
  runId: EntityId;
  dimension: CertificationCoverageDimension;
};

export function CertificationRunCoverageQuery({ runId, dimension, ...presentation }: Props) {
  const state = useCertificationRunCoverageQuery(runId, dimension);
  return <CertificationRunCoverageResult {...presentation} state={state} />;
}

export function CertificationRunCoverageResult({ state, ...presentation }: Omit<Props, 'runId' | 'dimension'> & {
  state: ReturnType<typeof useCertificationRunCoverageQuery>;
}) {
  const { query, selection, changePage, changeSearch, changeSort } = state;
  const data = query.data;
  return <CertificationRunCoveragePanel {...presentation} rows={data?.items ?? []} remote={{
    total: data?.total ?? 0,
    unfilteredTotal: data?.unfilteredTotal ?? 0,
    page: data?.page ?? selection.page,
    pageSize: data?.pageSize ?? selection.pageSize,
    search: selection.search,
    sortModel: selection.sortBy ? [{ field: selection.sortBy, sort: selection.sortDir }] : [],
    loading: query.isPending,
    refreshing: query.isFetching,
    error: query.error?.message ?? null,
    onSearchChange: changeSearch,
    onSortModelChange: model => changeSort(model[0]?.field ?? '', model[0]?.sort ?? 'asc'),
    onPageChange: changePage,
    onRetry: () => { void query.refetch(); },
  }} />;
}
