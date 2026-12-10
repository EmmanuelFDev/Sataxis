import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { updateBusinessProcessStatus } from '../api/businessProcessesRepository';
import type { BusinessProcessItem } from '../types/businessProcess.types';

export function useBusinessProcessStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ item, reason }: { item: BusinessProcessItem; reason: string | null }) => updateBusinessProcessStatus(
      item,
      item.status === 'Active' ? 'Inactive' : 'Active',
      reason,
    ),
  });

  const handleToggle = useCallback(async (item: BusinessProcessItem, reason: string | null) => {
    if (item.deletionPending) return false;
    const activating = item.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'businessProcess',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al cambiar el estado del proceso de negocio',
        },
      );
      if (result === false) return false;
      await invalidateDomain('businessProcesses');
      return true;
    } catch {
      return false;
    }
  }, [invalidateDomain, mutation, runTrackedOperation]);

  return {
    handleToggle,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
