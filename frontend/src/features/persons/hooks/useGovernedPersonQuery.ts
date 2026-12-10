import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { PERSON_GOVERNED_REALTIME_CHANGE_TYPES } from '../domain/personGovernedRealtime';
import { useSynchronizeGovernedEntityCache } from '@/shared/governed-operations/useSynchronizeGovernedEntityCache';
import type { Person } from '../domain/types/personTypes';
import { getPerson } from '../api/peopleRepository';

export function isApiNotFoundError(error: unknown): boolean {
  return Number((error as { status?: unknown } | null)?.status) === 404;
}

export async function getPersonOrDeleted(id: EntityId, signal?: AbortSignal): Promise<Person | null> {
  try {
    return await getPerson(id, signal);
  } catch (error) {
    if (isApiNotFoundError(error)) return null;
    throw error;
  }
}

export function useGovernedPersonQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    queryKey: id
      ? DOMAIN_QUERIES.persons.keys.item(id)
      : [...DOMAIN_QUERIES.persons.keys.domain, 'item', null],
    queryFn: ({ signal }) => getPersonOrDeleted(id!, signal),
    enabled: Boolean(id),
    staleTime: 0,
    gcTime: 0,
    meta: governedOperationItemQueryMeta<Person>(
      'Person',
      ids => Promise.all(ids.map(item => getPerson(item))),
      PERSON_GOVERNED_REALTIME_CHANGE_TYPES,
    ),
    refetchOnMount: 'always',
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.pendingOperations,
    ),
    refetchIntervalInBackground: false,
  });
  useSynchronizeGovernedEntityCache({
    detail: query.data,
    tableQueryKey: DOMAIN_QUERIES.persons.keys.table,
    enabled: query.isSuccess && query.isFetchedAfterMount && !query.isRefetchError,
    detailUpdatedAt: query.dataUpdatedAt,
  });
  return query;
}
