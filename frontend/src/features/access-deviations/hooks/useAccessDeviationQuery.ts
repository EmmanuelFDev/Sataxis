import { useQuery } from '@tanstack/react-query';
import { useRef } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { getAccessDeviation } from '../api/accessDeviationsRepository';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import type { AccessDeviation } from '../domain/accessDeviationTypes';

export function useAccessDeviationQuery(id?: string | null) {
  const query = useQuery({ ...DOMAIN_QUERIES.accessDeviations.item,
    queryKey: DOMAIN_QUERIES.accessDeviations.keys.item(id ?? ''), enabled: Boolean(id),
    queryFn: async ({ signal }) => mapAccessDeviation(await getAccessDeviation(id!, signal)),
    meta: governedOperationItemQueryMeta<AccessDeviation>('AccessDeviation'),
    staleTime: 0,
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(visibleEntityOperations(current.state.data)),
    refetchIntervalInBackground: false,
  });
  const freshRead = useRef({ id, ready: false });
  if (freshRead.current.id !== id) freshRead.current = { id, ready: false };
  if (query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching) freshRead.current.ready = true;
  return { ...query,
    data: freshRead.current.ready ? query.data : undefined,
    isLoading: !freshRead.current.ready && (query.isLoading || query.isFetching),
  };
}
