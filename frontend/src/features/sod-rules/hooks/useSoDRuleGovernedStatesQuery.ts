import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedEntityStateArrayQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { getSoDRuleGovernedStates } from '../api/sodRulesRepository';

export function useSoDRuleGovernedStatesQuery() {
  return useQuery({
    queryKey: DOMAIN_QUERIES.sodRules.keys.governedStates,
    queryFn: getSoDRuleGovernedStates,
    staleTime: 0,
    gcTime: DOMAIN_QUERIES.sodRules.item.gcTime,
    meta: governedEntityStateArrayQueryMeta('SoDRule'),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.flatMap(state => state.governedOperations),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.flatMap(state => state.governedOperations),
    ),
    refetchIntervalInBackground: false,
  });
}
