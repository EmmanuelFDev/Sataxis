import { useCallback } from 'react';
import { useMutation } from '@tanstack/react-query';
import { useInvalidateDomain } from '@/shared/hooks/useInvalidateDomain';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { getLaborRoleModel, updateLaborRoleModel } from '../api/laborRolesRepository';
import type { LaborRoleListItem } from '../domain/laborRoleTypes';

export function useLaborRoleStatusMutation() {
  const invalidateDomain = useInvalidateDomain();
  const { runTrackedOperation } = useGovernedOperationToast();
  const mutation = useMutation({
    mutationFn: async ({ item, reason }: { item: LaborRoleListItem; reason: string | null }) => {
      const current = await getLaborRoleModel(item.id);
      if (current.modelChangePending)
        throw new Error('El Rol Laboral ya tiene un cambio pendiente.');
      if (current.status !== item.status)
        throw new Error('El estado del Rol Laboral cambió. Actualice el listado antes de continuar.');
      const baseline = {
        code: current.code,
        name: current.name,
        description: current.description,
        criticality: current.criticality,
        status: current.status,
        technicalRoleIds: current.technicalRoles.map(role => role.id),
        technicalPermissionIds: current.technicalPermissions.map(permission => permission.id),
        rowVersion: current.rowVersion,
        reason: null,
      };
      const targetStatus = current.status === 'Active' ? 'Inactive' : 'Active';
      return updateLaborRoleModel(item.id, {
        ...baseline,
        status: targetStatus,
        reason,
      }, baseline);
    },
  });

  const handleToggle = useCallback(async (item: LaborRoleListItem, reason: string | null) => {
    if (item.deletionPending) return false;
    const activating = item.status !== 'Active';
    try {
      const result = await runTrackedOperation(
        mutation.mutateAsync({ item, reason }),
        {
          kind: 'laborRole',
          action: activating ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al cambiar el estado del Rol Laboral',
        },
      );
      if (result === false) return false;
      await invalidateDomain('laborRoles');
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
