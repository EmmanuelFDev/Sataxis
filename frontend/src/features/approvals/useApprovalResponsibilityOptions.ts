import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import type { ApprovalFlowContext, ApprovalStructureType } from './approvalTypes';

export interface ApprovalResponsibilityOption {
  id: string;
  label: string;
  multiple: boolean;
  incompatibleReason: string | null;
}

export function useApprovalResponsibilityOptions(context: ApprovalFlowContext | undefined, enabled: boolean, structureType?: ApprovalStructureType) {
  const operations = [...(context?.operations ?? [])].sort();
  const entityType = context?.entityType ?? '';
  return useQuery({
    queryKey: ['approval-responsibilities', entityType, operations, structureType],
    enabled: enabled && Boolean(entityType) && operations.length > 0,
    queryFn: async ({ signal }) => {
      const query = new URLSearchParams({ entityType });
      operations.forEach(operation => query.append('operations', operation));
      if (structureType) query.set('structureType', structureType);
      const options = await api.raw<ApprovalResponsibilityOption[]>(`/api/approval-responsibilities/options?${query}`, { signal: signal });
      if (!Array.isArray(options)) throw new Error('No se pudo leer el catálogo de responsabilidades.');
      return options;
    },
  });
}
