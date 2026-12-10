import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { getAccessGovernancePolicy } from '../api/accessGovernancePoliciesRepository';
import type { AccessGovernancePolicy } from '../domain/accessGovernancePolicyModel';

export function useAccessGovernancePolicyQuery(
  id: EntityId | null | undefined,
  placeholder?: AccessGovernancePolicy,
) {
  return useQuery({
    ...DOMAIN_QUERIES.accessGovernancePolicies.item,
    queryKey: DOMAIN_QUERIES.accessGovernancePolicies.keys.item(id ?? ''),
    queryFn: ({ signal }) => getAccessGovernancePolicy(id!, signal),
    enabled: Boolean(id),
    placeholderData: placeholder,
    staleTime: 0,
    refetchOnMount: 'always',
    meta: { ...governedOperationItemQueryMeta('AccessGovernancePolicy'), ...queryErrorNotification(
      'No se pudo cargar la política de gobierno',
      'access-governance-policy-detail-error',
    ) },
  });
}
