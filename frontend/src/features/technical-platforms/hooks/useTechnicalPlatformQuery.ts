import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import {
  governedOperationFallbackInterval,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import { ApiError } from '@/services/api';
import { getTechnicalPlatform } from '../api/technicalPlatformsRepository';

export function useTechnicalPlatformQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.technicalPlatforms.keys.item(id)
      : [...DOMAIN_QUERIES.technicalPlatforms.keys.domain, 'item', null],
    queryFn: ({ signal }) => getTechnicalPlatform(id!, signal),
    enabled: Boolean(id),
    ...DOMAIN_QUERIES.technicalPlatforms.item,
    staleTime: 0,
    meta: governedOperationItemQueryMeta('TechnicalPlatform'),
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.governedOperations,
    ),
    refetchIntervalInBackground: false,
    retry: (failureCount, error) => !(error instanceof ApiError && error.status === 404)
      && failureCount < 2,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.technicalPlatforms.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
