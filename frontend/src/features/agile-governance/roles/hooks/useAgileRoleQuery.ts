import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getAgileRole } from '../api/agileRolesRepository';

export function useAgileRoleQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.agileRoles.keys.item(id)
      : [...DOMAIN_QUERIES.agileRoles.keys.domain, 'item', null],
    queryFn: ({ signal }) => getAgileRole(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.agileRoles.item.gcTime,
    meta: withAgilePopulationDependencies('AgileRole', governedOperationItemQueryMeta('AgileRole')),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.agileRoles.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
