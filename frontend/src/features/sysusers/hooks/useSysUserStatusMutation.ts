import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { normalizeSysUserPayload } from '../domain/sysUserPresentation';
import type { SysUser } from '../domain/sysUserTypes';
import { sysUserApprovalWarning, updateSysUser } from '../api/sysUsersRepository';

function isBlocked(item: SysUser) {
  return item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
}

export function useSysUserStatusMutation() {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const activation = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Activate' });
  const deactivation = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Deactivate' });
  const mutation = useMutation({
    mutationFn: ({ item, operationReason }: { item: SysUser; operationReason: string }) => updateSysUser(
      item,
      { ...normalizeSysUserPayload({ ...item, isActive: !item.isActive }, item.personId), operationReason },
    ),
  });

  const handleToggle = useCallback(async (item: SysUser) => {
    if (isBlocked(item)) return false;
    const activating = !item.isActive;
    const policy = activating ? activation : deactivation;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    let warning = '';
    if (!activating) {
      try { warning = await sysUserApprovalWarning(item.id); }
      catch { warning = 'No se pudo anticipar el impacto en las solicitudes. SATAxis actualizará las aprobaciones afectadas al aplicar el cambio.'; }
    }
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode,
      requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: activating ? 'Activar usuario' : 'Desactivar usuario',
      message: [`¿${activating ? 'Activar' : 'Desactivar'} el Usuario del Sistema ${item.username}?`, warning].filter(Boolean).join('\n\n'),
      confirmLabel: activating ? 'Activar' : 'Desactivar',
    });
    if (operationReason === null) return false;
    const result = await runTrackedOperation(
      mutation.mutateAsync({ item, operationReason }),
      {
        kind: 'sysUser',
        action: activating ? 'activate' : 'deactivate',
        entityId: String(item.id),
        itemLabel: item.username || item.email,
        errorTitle: 'No se pudo cambiar el estado del usuario',
      },
    );
    if (result === false) return false;
    const primaryRefetch = 'active' as const;
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysUsers.keys.domain, refetchType: primaryRefetch }),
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
