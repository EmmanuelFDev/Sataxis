import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function useBusinessProcessQuery(id: EntityId | null | undefined) {
  const query = useQuery<BusinessProcessItem>({
    queryKey: id
      ? DOMAIN_QUERIES.businessProcesses.keys.item(id)
      : [...DOMAIN_QUERIES.businessProcesses.keys.domain, 'item', null],
    queryFn: ({ signal }) => api.get<BusinessProcessItem>('businessprocesses', id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.businessProcesses.item.gcTime,
    meta: { ...governedOperationItemQueryMeta('BusinessProcess'), ...queryErrorNotification('No se pudo actualizar el proceso de negocio.') },
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.businessProcesses.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
