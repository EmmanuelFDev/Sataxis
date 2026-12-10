import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getCostCenter } from '../api/costCentersRepository';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import type { CostCenter } from '../domain/costCenterTypes';

export function useCostCenterQuery(id: EntityId | null | undefined) {
  const query = useQuery<CostCenter>({
    queryKey: id
      ? DOMAIN_QUERIES.costCenters.keys.item(id)
      : [...DOMAIN_QUERIES.costCenters.keys.domain, 'item', null],
    queryFn: ({ signal }) => getCostCenter(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.costCenters.item.gcTime,
    meta: { ...governedOperationItemQueryMeta('CostCenter'), ...queryErrorNotification('No se pudo actualizar el centro de costo.') },
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.costCenters.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
