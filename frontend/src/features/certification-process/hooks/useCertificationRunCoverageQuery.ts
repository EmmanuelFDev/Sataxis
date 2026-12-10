import { useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import type { CertificationCoverageDimension, CertificationRunCoverageQuery } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';

export function useCertificationRunCoverageQuery(runId: EntityId, dimension: CertificationCoverageDimension) {
  const initialSelection = (): CertificationRunCoverageQuery => ({
    dimension, page: 1, pageSize: 5, search: '', sortBy: 'label', sortDir: 'asc',
  });
  const [state, setState] = useState(() => ({ runId, query: initialSelection() }));
  const selection = state.runId === runId && state.query.dimension === dimension ? state.query : initialSelection();
  const update = (change: (previous: CertificationRunCoverageQuery) => CertificationRunCoverageQuery) =>
    setState(previous => ({ runId, query: change(previous.runId === runId && previous.query.dimension === dimension
      ? previous.query : initialSelection()) }));
  const query = useQuery({
    ...DOMAIN_QUERIES.certificationCampaignRuns.item,
    queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.coverage(runId, selection),
    queryFn: ({ signal }) => certificationExecutionsApi.fetchRunCoverage(runId, selection, signal),
    placeholderData: keepPreviousData,
    gcTime: 0,
    meta: queryErrorNotification('No se pudo cargar la cobertura de certificación.'),
  });
  return {
    query, selection,
    changeSearch: (search: string) => update(previous => ({ ...previous, search, page: 1, pageSize: 5 })),
    changeSort: (sortBy: string, sortDir: 'asc' | 'desc') => update(previous => ({ ...previous, sortBy, sortDir, page: 1, pageSize: 5 })),
    changePage: (page: number, pageSize = selection.pageSize) => update(previous => ({ ...previous,
      page: pageSize === previous.pageSize ? page : 1, pageSize })),
  };
}
