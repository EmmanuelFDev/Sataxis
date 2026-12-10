import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { getActionGovernancePolicy } from '../api/accessApprovalPolicyRepository';
import type { ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';

export function useActionGovernancePolicyQuery(
  id: EntityId | null | undefined,
  placeholder?: ActionGovernancePolicy,
) {
  return useQuery({
    ...DOMAIN_QUERIES.actionGovernancePolicies.item,
    queryKey: DOMAIN_QUERIES.actionGovernancePolicies.keys.item(id ?? ''),
    queryFn: ({ signal }) => getActionGovernancePolicy(id!, signal),
    enabled: Boolean(id),
    placeholderData: placeholder,
    staleTime: 0,
    refetchOnMount: 'always',
    meta: { ...governedOperationItemQueryMeta('ActionGovernancePolicy'), ...queryErrorNotification(
      'No se pudo cargar la política de aprobación',
      'action-governance-policy-detail-error',
    ) },
  });
}
