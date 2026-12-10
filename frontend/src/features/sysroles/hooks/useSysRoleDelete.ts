import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { actionExecutionDeleteConfirmation } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { deleteSysRole } from '../api/sysRolesRepository';
import { sysRoleDeletionImpact, type SysRoleRow } from '../sysRolesModel';

export function useSysRoleDelete(mode: ActionExecutionMode | undefined, requiredApprovalCount = 0) {
  const [isDeleting, setIsDeleting] = useState(false);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'SysRole', operationType: 'Delete' });

  const handleDelete = useCallback(async (item: SysRoleRow) => {
    if (!mode || !reasonPolicy.isReady || !reasonPolicy.operationReasonMode || item.isSystemRole || item.deletionPending
      || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)) return false;
    const confirmation = actionExecutionDeleteConfirmation(
      {
        mode,
        requiredApprovalCount,
        isGoverned: mode === 'Governed',
        requiresApproval: mode === 'Governed' && requiredApprovalCount > 0,
      },
      `el rol de acceso ${item.name || item.code}`,
      sysRoleDeletionImpact(item),
    );
    const reason = await confirmOperationReason('edit', {
      mode: reasonPolicy.operationReasonMode,
      requiredByApproval: reasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: 'Eliminar rol de acceso',
      message: confirmation.message,
      confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
    });
    if (reason === null) return false;

    setIsDeleting(true);
    try {
      const result = await runTrackedOperation(
        deleteSysRole(item.id, reason.trim() || null),
        {
          kind: 'sysRole',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name || item.code,
          errorTitle: 'No se pudo eliminar el rol de acceso',
        },
      );
      if (result === false) return false;
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.sysRoles.keys.domain,
        refetchType: 'active',
      });
      return true;
    } finally {
      setIsDeleting(false);
    }
  }, [mode, queryClient, requiredApprovalCount, reasonPolicy, runTrackedOperation]);

  return { handleDelete, isDeleting };
}
