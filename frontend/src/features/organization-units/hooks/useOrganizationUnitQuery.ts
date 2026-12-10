import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getOrganizationUnit } from '../api/organizationUnitsRepository';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function useOrganizationUnitQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.organizationUnits.keys.item(id)
      : [...DOMAIN_QUERIES.organizationUnits.keys.domain, 'item', null],
    queryFn: ({ signal }) => getOrganizationUnit(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.organizationUnits.item.gcTime,
    meta: {
      ...governedOperationItemQueryMeta<OrganizationUnit>('OrganizationUnit'),
      ...queryErrorNotification('No se pudo actualizar la unidad organizativa.'),
    },
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.organizationUnits.keys.catalog,
    collectionKey: 'units',
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
