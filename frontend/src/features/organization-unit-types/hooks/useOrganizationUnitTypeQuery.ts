import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';

export function useOrganizationUnitTypeQuery(id: EntityId | null | undefined) {
  const query = useQuery<OrganizationUnitTypeItem>({
    queryKey: id
      ? DOMAIN_QUERIES.organizationUnitTypes.keys.item(id)
      : [...DOMAIN_QUERIES.organizationUnitTypes.keys.domain, 'item', null],
    queryFn: ({ signal }) => api.get<OrganizationUnitTypeItem>('organizationunittypes', id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.organizationUnitTypes.item.gcTime,
    meta: governedOperationItemQueryMeta('OrganizationUnitType'),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.organizationUnitTypes.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
