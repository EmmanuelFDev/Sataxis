import { useCallback, useState } from 'react';
import { api, type DeleteExecutionResult } from '@/services/api';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';

export interface UseOrganizationUnitTypeDeleteOptions {
  onDeleted?: (item: OrganizationUnitTypeItem) => void;
  mode: ActionExecutionMode | undefined;
}

/**
 * Hook para eliminar tipos de unidad organizativa.
 * Centraliza la ejecución, el aviso y el refresco de caché. La página confirma y captura el Motivo.
 */
export function useOrganizationUnitTypeDelete({
  onDeleted,
  mode,
}: UseOrganizationUnitTypeDeleteOptions) {
  const invalidateDomain = useInvalidateDomain();
  const [isDeleting, setIsDeleting] = useState(false);
  const { runTrackedOperation } = useGovernedOperationToast();

  const handleDelete = useCallback(
    async (item: OrganizationUnitTypeItem, reason: string | null): Promise<boolean> => {
      if (!mode) return false;
      setIsDeleting(true);
      try {
        const result = await runTrackedOperation(
          api.raw<DeleteExecutionResult>(`/api/organizationunittypes/${item.id}`, { method: 'DELETE', body: JSON.stringify({ operationReason: reason }) }),
          {
            kind: 'organizationUnitType',
            action: 'delete',
            entityId: String(item.id),
            itemLabel: item.name,
            errorTitle: 'Error al eliminar el tipo de unidad organizativa',
          },
        );
        if (result === false) return false;

        await invalidateDomain('organizationUnitTypes');
        onDeleted?.(item);

        return true;
      } catch {
        return false;
      } finally {
        setIsDeleting(false);
      }
    },
    [invalidateDomain, onDeleted, runTrackedOperation, mode]
  );

  return {
    handleDelete,
    isDeleting,
  };
}
