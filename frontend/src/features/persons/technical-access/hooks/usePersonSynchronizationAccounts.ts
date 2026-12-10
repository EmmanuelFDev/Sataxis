import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { getSynchronizationAccounts } from '../api/personAccessModelRepository';

export function usePersonSynchronizationAccounts(personId: EntityId | null, enabled: boolean) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.accounts.keys.synchronizationList(personId),
    queryFn: ({ signal }) => getSynchronizationAccounts(personId!, signal),
    enabled: enabled && Boolean(personId),
    ...DOMAIN_QUERIES.accounts.list,
  });
}
