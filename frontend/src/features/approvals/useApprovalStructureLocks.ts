import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';

export interface ApprovalStructureLock {
  operation: string;
  requestId: string;
  title: string;
}

export function useApprovalStructureLocks(family: 'Access' | 'Model', policyId?: string) {
  const resource = family === 'Access' ? 'accessgovernancepolicies' : 'accesschangetasks/actiongovernance/policies';
  return useQuery({
    queryKey: ['approval-structure-locks', family, policyId],
    enabled: Boolean(policyId),
    queryFn: ({ signal }) => api.raw<ApprovalStructureLock[]>(`/api/${resource}/${policyId}/structure-locks`, { signal: signal }),
  });
}
