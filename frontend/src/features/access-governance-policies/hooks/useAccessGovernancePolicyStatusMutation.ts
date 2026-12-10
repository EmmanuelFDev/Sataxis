import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { setAccessGovernancePolicyStatus } from '../api/accessGovernancePoliciesRepository';
import type { AccessGovernancePolicy } from '../domain/accessGovernancePolicyModel';

interface StatusVariables {
  row: AccessGovernancePolicy;
  activating: boolean;
  globalScope: boolean;
  operationReason: string | null;
}

export function useAccessGovernancePolicyStatusMutation() {
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ row, activating, globalScope, operationReason }: StatusVariables) =>
      setAccessGovernancePolicyStatus(
        row,
        activating ? 'Active' : 'Inactive',
        activating && globalScope,
        operationReason,
      ),
  });

  const changeStatus = useCallback(async (
    row: AccessGovernancePolicy,
    globalScope: boolean,
    operationReason: string | null,
  ) => {
    const activating = row.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ row, activating, globalScope, operationReason }),
        {
          kind: 'accessGovernancePolicy',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(row.id),
          itemLabel: row.name,
          errorTitle: activating
            ? 'No se pudo activar la política de gobierno'
            : 'No se pudo desactivar la política de gobierno',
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
    changeStatus,
    pendingId: mutation.isPending ? mutation.variables?.row.id ?? null : null,
  };
}
