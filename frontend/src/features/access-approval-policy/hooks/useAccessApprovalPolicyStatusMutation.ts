import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import {
  activateActionGovernancePolicy,
  deactivateActionGovernancePolicy,
} from '../api/accessApprovalPolicyRepository';
import type { ActionGovernancePolicy } from '../domain/accessApprovalPolicyTypes';

interface StatusVariables {
  row: ActionGovernancePolicy;
  activating: boolean;
  operationReason: string | null;
}

export function useAccessApprovalPolicyStatusMutation() {
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ row, activating, operationReason }: StatusVariables) => activating
      ? activateActionGovernancePolicy(row, operationReason)
      : deactivateActionGovernancePolicy(row, operationReason),
  });

  const toggleStatus = useCallback(async (row: ActionGovernancePolicy, operationReason: string | null) => {
    const activating = row.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ row, activating, operationReason }),
        {
          kind: 'actionGovernancePolicy',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(row.id),
          itemLabel: row.name,
          errorTitle: activating
            ? 'No se pudo activar la política de aprobación'
            : 'No se pudo desactivar la política de aprobación',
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
    toggleStatus,
    pendingId: mutation.isPending ? String(mutation.variables?.row.id ?? '') : null,
  };
}
