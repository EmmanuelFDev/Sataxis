import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { updateOrganizationUnitTypeStatus } from '../api/organizationUnitTypeUpdate';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';

export function useOrganizationUnitTypeStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ item, reason }: { item: OrganizationUnitTypeItem; reason: string | null }) => updateOrganizationUnitTypeStatus(
      item,
      item.status === 'Active' ? 'Inactive' : 'Active',
      reason,
    ),
  });

  const handleToggle = useCallback(async (item: OrganizationUnitTypeItem, reason: string | null) => {
    if (item.deletionPending) return false;
    const activating = item.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'organizationUnitType',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al cambiar el estado del tipo de unidad',
        },
      );
      if (result === false) return false;
      await invalidateDomain('organizationUnitTypes');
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
