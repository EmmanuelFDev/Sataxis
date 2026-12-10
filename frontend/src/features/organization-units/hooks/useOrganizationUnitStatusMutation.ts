import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { updateOrganizationUnit } from '../api/organizationUnitsRepository';
import { organizationUnitPayloadFrom } from '../domain/organizationUnitModel';
import { hasPendingOrganizationUnitOperation } from '../domain/organizationUnitGovernance';

export function useOrganizationUnitStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: ({ item, reason }: { item: OrganizationUnit; reason: string | null }) => updateOrganizationUnit(
      item.id,
      item,
      organizationUnitPayloadFrom(item, {
        status: item.status === 'Active' ? 'Inactive' : 'Active',
        operationReason: reason,
      }),
    ),
  });

  const handleToggle = useCallback(async (item: OrganizationUnit, reason: string | null) => {
    if (hasPendingOrganizationUnitOperation(item)) {
      return false;
    }
    const activating = item.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'organizationUnit',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al cambiar el estado de la unidad organizativa',
        },
      );
      if (result === false) return false;
      const pending = Boolean(result.governedTask || result.reconciliationTaskId);
      await invalidateDomain('organizationUnits');
      if (!pending) {
        await queryClient.refetchQueries({
          queryKey: DOMAIN_QUERIES.organizationUnits.keys.item(item.id),
          exact: true,
          type: 'active',
        });
      }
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
