import { useCallback } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { updateSysGroup } from '../api/sysGroupsRepository';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { SysGroup } from '../sysGroupTypes';

function isBlocked(item: SysGroup) {
  return item.deletionPending || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork);
}

export function useSysGroupStatusMutation() {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const activation = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'Activate' });
  const deactivation = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'Deactivate' });
  const mutation = useMutation({
    mutationFn: ({ item, operationReason }: { item: SysGroup; operationReason: string }) => updateSysGroup(item, {
      code: item.code,
      name: item.name,
      description: item.description,
      groupSource: item.groupSource,
      externalAccountName: item.externalAccountName,
      isActive: !item.isActive,
      operationReason,
    }),
  });

  const handleToggle = useCallback(async (item: SysGroup) => {
    if (isBlocked(item)) return false;
    const activating = !item.isActive;
    const policy = activating ? activation : deactivation;
    if (!policy.isReady || !policy.operationReasonMode) return false;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      message: `¿Querés ${activating ? 'activar' : 'desactivar'} el Grupo de acceso «${item.name || item.code}»?`,
      confirmLabel: activating ? 'Activar' : 'Desactivar', cancelLabel: 'Cancelar',
    });
    if (operationReason === null) return false;
    const result = await runTrackedOperation(
      mutation.mutateAsync({ item, operationReason }),
      {
        kind: 'sysGroup',
        action: activating ? 'activate' : 'deactivate',
        entityId: String(item.id),
        itemLabel: item.name || item.code,
        errorTitle: 'No se pudo cambiar el estado del grupo',
      },
    );
    if (result === false) return false;
    const primaryRefetch = 'active' as const;
    await queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.sysGroups.keys.domain,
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
