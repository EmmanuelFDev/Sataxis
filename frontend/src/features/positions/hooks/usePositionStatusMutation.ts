import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { getPositionLaborRoleModel, updatePositionLaborRoleModel } from '../api/positionsRepository';
import type { PositionDetail, PositionListItem } from '../domain/types/positionTypes';

export function usePositionStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const { notifyError } = useToastNotification();
  const { runTrackedOperation } = useGovernedOperationToast();
  const prepare = useCallback(async (item: PositionListItem): Promise<PositionDetail | null> => {
    try {
      const current = await getPositionLaborRoleModel(item.id);
      if (current.modelChangePending || current.pendingChanges > 0) throw new Error('La Posición ya tiene un cambio pendiente.');
      if (current.status !== item.status) throw new Error('El estado de la Posición cambió. Actualice la lista antes de continuar.');
      return current;
    } catch (error) {
      notifyError(error, 'No se pudo preparar el cambio de estado de la Posición');
      return null;
    }
  }, [notifyError]);
  const mutation = useMutation({
    mutationFn: async ({ item: current, reason }: { item: PositionDetail; reason: string | null }) => {
      const baseline = {
        code: current.code,
        name: current.name,
        description: current.description,
        criticality: current.criticality,
        responsiblePersonId: current.responsiblePersonId ?? null,
        status: current.status,
        laborRoleIds: current.laborRoles.map(role => role.id),
        rowVersion: current.rowVersion,
        operationReason: null,
      };
      const targetStatus = current.status === 'Active' ? 'Inactive' : 'Active';
      return updatePositionLaborRoleModel(current.id, {
        ...baseline,
        status: targetStatus,
        operationReason: reason,
      }, baseline);
    },
  });

  const handleToggle = useCallback(async (item: PositionDetail, reason: string | null) => {
    if (item.deletionPending || item.modelChangePending) return false;
    const activating = item.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'position',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al cambiar el estado de la Posición',
        },
      );
      if (result === false) return false;
      await invalidateDomain('positions');
      return true;
    } catch {
      return false;
    }
  }, [invalidateDomain, mutation, runTrackedOperation]);

  return {
    prepare,
    handleToggle,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
