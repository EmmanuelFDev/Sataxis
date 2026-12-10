import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { getSquad } from '../api/squadsRepository';

export function useSquadQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: DOMAIN_QUERIES.agileSquads.keys.item(id ?? null), queryFn: ({ signal }) => getSquad(id!, signal), enabled: Boolean(id),
    staleTime: 0, gcTime: DOMAIN_QUERIES.agileSquads.item.gcTime,
    meta: withAgilePopulationDependencies('Squad', governedOperationItemQueryMeta('Squad')),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations ?? current.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.agileSquads.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.agileStructures.keys.overview,
    collectionKey: 'nodes',
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
