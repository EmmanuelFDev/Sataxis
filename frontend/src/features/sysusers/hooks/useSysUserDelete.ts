import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { actionExecutionDeleteConfirmation } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { deleteSysUser, sysUserApprovalWarning } from '../api/sysUsersRepository';
import { sysUserTitle } from '../domain/sysUserPresentation';
import type { SysUser } from '../domain/sysUserTypes';

export function useSysUserDelete(mode: ActionExecutionMode | undefined, requiredApprovalCount = 0) {
  const [isDeleting, setIsDeleting] = useState(false);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'SysUser', operationType: 'Delete' });

  const handleDelete = useCallback(async (item: SysUser) => {
    if (!mode || !reasonPolicy.isReady || !reasonPolicy.operationReasonMode || item.isBootstrapUser || item.deletionPending
      || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)) return false;
    const confirmation = actionExecutionDeleteConfirmation(
      {
        mode,
        requiredApprovalCount,
        isGoverned: mode === 'Governed',
        requiresApproval: mode === 'Governed' && requiredApprovalCount > 0,
      },
      `el usuario del sistema ${sysUserTitle(item)}`,
    );
    let warning: string;
    try { warning = await sysUserApprovalWarning(item.id); }
    catch { warning = 'No se pudo anticipar el impacto en las solicitudes. SATAxis actualizará las aprobaciones afectadas al aplicar el cambio.'; }
    const reason = await confirmOperationReason('edit', {
      mode: reasonPolicy.operationReasonMode,
      requiredByApproval: reasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: 'Eliminar usuario del sistema',
      message: [confirmation.message, warning].filter(Boolean).join('\n\n'),
      confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
    });
    if (reason === null) return false;

    setIsDeleting(true);
    try {
      const result = await runTrackedOperation(
        deleteSysUser(item.id, reason.trim() || null),
        {
          kind: 'sysUser',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.username || item.email,
          errorTitle: 'No se pudo eliminar el usuario del sistema',
        },
      );
      if (result === false) return false;
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.sysUsers.keys.domain,
        refetchType: 'active',
      });
      return true;
    } finally {
      setIsDeleting(false);
    }
  }, [mode, queryClient, requiredApprovalCount, reasonPolicy, runTrackedOperation]);

  return { handleDelete, isDeleting };
}
