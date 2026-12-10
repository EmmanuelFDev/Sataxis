import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getSysGroup } from '../api/sysGroupsRepository';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function useSysGroupQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.sysGroups.keys.item(id)
      : [...DOMAIN_QUERIES.sysGroups.keys.domain, 'item', null],
    queryFn: ({ signal }) => getSysGroup(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.sysGroups.item.gcTime,
    meta: {
      ...governedOperationItemQueryMeta('SysGroup'),
      ...queryErrorNotification('No se pudo actualizar el grupo del sistema.', 'sys-group-detail'),
    },
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(visibleEntityOperations(current.state.data)),
    refetchIntervalInBackground: false,
  });

  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.sysGroups.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });

  return query;
}
