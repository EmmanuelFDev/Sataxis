import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import type { OperationReasonMode } from '../domain/accessApprovalPolicyTypes';
import { actionExecutionPoliciesQueryKey } from './useActionExecutionPolicy';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';

/** Motivo de operaciones que no tienen una política CM específica. */
export function useGeneralOperationReasonMode(enabled = true) {
  const query = useQuery({
    queryKey: [...actionExecutionPoliciesQueryKey, 'reason-mode'],
    queryFn: ({ signal }) => api.raw<{ mode: OperationReasonMode }>(
      '/api/resource-operation-policies/reason-mode', { signal }),
    enabled,
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
    retry: false,
    meta: queryErrorNotification('No se pudo consultar el modo general de Motivo'),
  });
  return {
    mode: enabled ? query.data?.mode : undefined,
    isReady: enabled && query.isSuccess && !query.isFetching,
  };
}
