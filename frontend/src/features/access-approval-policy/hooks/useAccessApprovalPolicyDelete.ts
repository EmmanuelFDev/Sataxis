import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { deleteActionGovernancePolicy } from '../api/accessApprovalPolicyRepository';
import type { ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';

export function useAccessApprovalPolicyDelete() {
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ row, operationReason }: { row: ActionGovernancePolicy; operationReason: string | null }) =>
      deleteActionGovernancePolicy(String(row.id), operationReason),
  });

  const removePolicy = useCallback(async (row: ActionGovernancePolicy, operationReason: string | null) => {
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ row, operationReason }),
        {
          kind: 'actionGovernancePolicy',
          action: 'delete',
          entityId: String(row.id),
          itemLabel: row.name,
          errorTitle: 'No se pudo eliminar la política de aprobación',
        },
      );
      await refresh();
      return result !== false;
    } catch {
      await refresh();
      return false;
    }
  }, [mutation, refresh, runTrackedOperation]);

  return {
    removePolicy,
    pendingId: mutation.isPending ? String(mutation.variables?.row.id ?? '') : null,
  };
}
