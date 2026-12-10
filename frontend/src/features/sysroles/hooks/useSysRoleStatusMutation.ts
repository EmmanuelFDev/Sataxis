import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { updateSysRole } from '../api/sysRolesRepository';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { SysRoleRow } from '../sysRolesModel';

function isBlocked(item: SysRoleRow) {
  return item.deletionPending
    || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)
    || (item.code.toUpperCase() === 'SUPER_ADMIN' && item.isActive);
}

export function useSysRoleStatusMutation() {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const activation = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'Activate' });
  const deactivation = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'Deactivate' });
  const mutation = useMutation({
    mutationFn: ({ item, operationReason }: { item: SysRoleRow; operationReason: string }) => updateSysRole(item, {
      code: item.code,
      name: item.name,
      description: item.description,
      isActive: !item.isActive,
      sysMenuPermissionsJson: item.sysMenuPermissionsJson,
      operationReason,
    }),
  });

  const handleToggle = useCallback(async (item: SysRoleRow) => {
    if (isBlocked(item)) return false;
    const activating = !item.isActive;
    const policy = activating ? activation : deactivation;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      message: `¿Querés ${activating ? 'activar' : 'desactivar'} el Rol de acceso «${item.name || item.code}»?`,
      confirmLabel: activating ? 'Activar' : 'Desactivar', cancelLabel: 'Cancelar',
    });
    if (operationReason === null) return false;
    const result = await runTrackedOperation(
      mutation.mutateAsync({ item, operationReason }),
      {
        kind: 'sysRole',
        action: activating ? 'activate' : 'deactivate',
        entityId: String(item.id),
        itemLabel: item.name || item.code,
        errorTitle: 'No se pudo cambiar el estado del rol',
      },
    );
    if (result === false) return false;
    const primaryRefetch = 'active' as const;
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.sysRoles.keys.domain,
      refetchType: primaryRefetch,
    });
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain, refetchType: 'none' }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.domain, refetchType: 'none' }),
    ]);
    return true;
  }, [activation, deactivation, mutation, queryClient, runTrackedOperation]);

  return {
    handleToggle,
    pendingId: mutation.isPending ? mutation.variables?.item.id ?? null : null,
  };
}
