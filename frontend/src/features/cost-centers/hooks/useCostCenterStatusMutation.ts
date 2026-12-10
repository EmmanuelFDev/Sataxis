import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { updateCostCenterStatus } from '../api/costCentersRepository';
import type { CostCenter } from '../domain/costCenterTypes';

export function useCostCenterStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ item, reason }: { item: CostCenter; reason: string | null }) => updateCostCenterStatus(item, item.status === 'Active' ? 'Inactive' : 'Active', reason),
  });

  const handleToggle = useCallback(async (item: CostCenter, reason: string | null): Promise<boolean> => {
    if (item.deletionPending) return false;

    try {
      const activating = item.status === 'Inactive';
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'costCenter',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: activating
            ? 'Error al activar el centro de costo'
            : 'Error al desactivar el centro de costo',
        },
      );
      if (result === false) return false;
      queryClient.setQueryData(
        DOMAIN_QUERIES.costCenters.keys.item(item.id),
        result,
      );
      await invalidateDomain('costCenters');
      return true;
    } catch {
      return false;
    }
  }, [invalidateDomain, mutation, queryClient, runTrackedOperation]);

  return {
    handleToggle,
    isPending: mutation.isPending,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
