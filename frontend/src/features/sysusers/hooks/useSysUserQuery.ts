import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { getSysUser } from '../api/sysUsersRepository';

export function useSysUserQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.sysUsers.keys.item(id)
      : [...DOMAIN_QUERIES.sysUsers.keys.domain, 'item', null],
    queryFn: ({ signal }) => getSysUser(id!, signal),
    enabled: Boolean(id),
    staleTime: DOMAIN_QUERIES.sysUsers.item.staleTime,
    gcTime: DOMAIN_QUERIES.sysUsers.item.gcTime,
    meta: {
      ...governedOperationItemQueryMeta('SysUser', ids => Promise.all(ids.map(item => getSysUser(item)))),
      ...queryErrorNotification('No se pudo actualizar el usuario del sistema.', 'sys-user-detail'),
    },
    refetchOnMount: 'always',
    refetchOnWindowFocus: current => current.state.status === 'error' ? 'always' : false,
    refetchOnReconnect: current => current.state.status === 'error' ? 'always' : true,
    refetchInterval: current => governedOperationFallbackInterval(visibleEntityOperations(current.state.data)),
    refetchIntervalInBackground: false,
  });

  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.sysUsers.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });

  return query;
}
