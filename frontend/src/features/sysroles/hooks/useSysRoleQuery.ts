import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getSysRole } from '../api/sysRolesRepository';

export function useSysRoleQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.sysRoles.keys.item(id)
      : [...DOMAIN_QUERIES.sysRoles.keys.domain, 'item', null],
    queryFn: ({ signal }) => getSysRole(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.sysRoles.item.gcTime,
    meta: governedOperationItemQueryMeta('SysRole'),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(visibleEntityOperations(current.state.data)),
    refetchIntervalInBackground: false,
  });

  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.sysRoles.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });

  return query;
}
