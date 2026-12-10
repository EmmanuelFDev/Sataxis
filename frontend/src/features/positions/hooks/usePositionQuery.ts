import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getPositionLaborRoleModel } from '../api/positionsRepository';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function usePositionQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.positions.keys.item(id)
      : [...DOMAIN_QUERIES.positions.keys.domain, 'item', null],
    queryFn: ({ signal }) => getPositionLaborRoleModel(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.positions.item.gcTime,
    meta: { ...governedOperationItemQueryMeta('Position'), ...queryErrorNotification('No se pudo actualizar la posición laboral.') },
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval([
      ...(current.state.data?.pendingOperations ?? current.state.data?.governedOperations ?? []),
      ...(current.state.data?.relationshipGovernedOperations ?? []),
    ]),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.positions.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
