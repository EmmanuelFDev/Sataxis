import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { deleteOrganizationUnit } from '../api/organizationUnitsRepository';
import { hasPendingOrganizationUnitOperation } from '../domain/organizationUnitGovernance';

export function useOrganizationUnitDelete(mode: ActionExecutionMode | undefined) {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({ mutationFn: ({ item, reason }: { item: OrganizationUnit; reason: string | null }) => deleteOrganizationUnit(item.id, reason) });

  const handleDelete = useCallback(async (item: OrganizationUnit, reason: string | null) => {
    if (!mode
      || hasPendingOrganizationUnitOperation(item)) {
      return false;
    }
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'organizationUnit',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al eliminar la unidad organizativa',
        },
      );
      if (result === false) return false;
      await invalidateDomain('organizationUnits');
      return true;
    } catch {
      return false;
    }
  }, [invalidateDomain, mode, mutation, runTrackedOperation]);

  return {
    handleDelete,
    isDeleting: mutation.isPending,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
