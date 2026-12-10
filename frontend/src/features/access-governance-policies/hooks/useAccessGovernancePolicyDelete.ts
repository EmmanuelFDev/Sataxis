import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernancePolicyRefresh } from '@/shared/governed-operations/useGovernancePolicyRefresh';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { deleteAccessGovernancePolicy } from '../api/accessGovernancePoliciesRepository';
import type { AccessGovernancePolicy } from '../domain/accessGovernancePolicyModel';

export function useAccessGovernancePolicyDelete() {
  const refresh = useGovernancePolicyRefresh();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ row, operationReason }: { row: AccessGovernancePolicy; operationReason: string | null }) =>
      deleteAccessGovernancePolicy(row.id, operationReason),
  });

  const removePolicy = useCallback(async (row: AccessGovernancePolicy, operationReason: string | null) => {
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ row, operationReason }),
        {
          kind: 'accessGovernancePolicy',
          action: 'delete',
          entityId: String(row.id),
          itemLabel: row.name,
          errorTitle: 'No se pudo eliminar la política de gobierno',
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
    pendingId: mutation.isPending ? mutation.variables?.row.id ?? null : null,
  };
}
