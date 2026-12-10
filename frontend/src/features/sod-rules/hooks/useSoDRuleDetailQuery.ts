import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import type { EntityId } from '@/shared/entityId';
import { getSoDRule } from '../api/sodRulesRepository';
import type { SoDRule } from '../api/sodRuleContracts';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

export function useSoDRuleDetailQuery(id: EntityId | null | undefined, initialData?: SoDRule | null) {
  const query = useQuery({
    ...DOMAIN_QUERIES.sodRules.item,
    queryKey: DOMAIN_QUERIES.sodRules.keys.item(id ?? ''),
    queryFn: ({ signal }) => getSoDRule(id!, signal),
    enabled: Boolean(id),
    initialData: initialData ?? undefined,
    staleTime: 0,
    meta: { ...governedOperationItemQueryMeta<SoDRule>('SoDRule'), ...queryErrorNotification('No se pudo actualizar la regla SoD.') },
    refetchOnMount: 'always',
    refetchInterval: currentQuery =>
      governedOperationFallbackInterval(currentQuery.state.data?.governedOperations),
    refetchIntervalInBackground: false,
  });

  return {
    query,
    rule: query.data ?? null,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error instanceof Error ? query.error.message : '',
    refetch: query.refetch,
  };
}
