import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { getPersonAccounts } from '../../api/personAccountsRepository';
import { dedupeAccountsForUi } from './usePersonAccountsTabQuery';
import { governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export interface UsePersonAccountsOptions {
  enabled?: boolean;
}

export function usePersonAccounts(
  personId: EntityId | null | undefined,
  { enabled = true }: UsePersonAccountsOptions = {},
) {
  const query = useQuery({
    queryKey: ['persons', personId, 'accounts'],
    queryFn: ({ signal }) => getPersonAccounts(personId!, signal),
    enabled: Boolean(personId && enabled),
    staleTime: 60_000,
    meta: governedRelatedCollectionQueryMeta('Person', personId),
  });

  const accounts = dedupeAccountsForUi(query.data ?? []);

  return {
    accounts,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error,
    refetch: query.refetch,
  };
}
