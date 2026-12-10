import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { deleteCostCenter } from '../api/costCentersRepository';
import type { CostCenter } from '../domain/costCenterTypes';

export interface UseCostCenterDeleteOptions {
  mode: ActionExecutionMode | undefined;
  onDeleted?: (item: CostCenter) => void;
}

export function useCostCenterDelete({
  mode,
  onDeleted,
}: UseCostCenterDeleteOptions) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: ({ item, reason }: { item: CostCenter; reason: string | null }) => deleteCostCenter(item.id, reason) });

  const handleDelete = useCallback(async (item: CostCenter, reason: string | null): Promise<boolean> => {
    if (!mode || item.deletionPending) return false;

    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'costCenter',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al eliminar el centro de costo',
        },
      );

      if (result === false) return false;
      await invalidateDomain('costCenters');
      onDeleted?.(item);
      return true;
    } catch {
      return false;
    }
  }, [invalidateDomain, mode, mutation, onDeleted, runTrackedOperation]);

  return {
    handleDelete,
    isDeleting: mutation.isPending,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
