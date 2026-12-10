import { useCallback } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { actionExecutionPoliciesQueryKey } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { isGovernedOperationQuery } from './governedOperationQuery';

export function useGovernancePolicyRefresh() {
  const client = useQueryClient();
  return useCallback(() => Promise.all([
    DOMAIN_QUERIES.actionGovernancePolicies, DOMAIN_QUERIES.accessGovernancePolicies,
    DOMAIN_QUERIES.accessChangeTasks, DOMAIN_QUERIES.accessRemediationTasks,
    DOMAIN_QUERIES.executionQueue, DOMAIN_QUERIES.notifications,
  ].map(domain => client.invalidateQueries({ queryKey: domain.keys.domain })).concat([
    client.invalidateQueries({ queryKey: actionExecutionPoliciesQueryKey }),
    client.invalidateQueries({ predicate: isGovernedOperationQuery }),
  ])), [client]);
}
