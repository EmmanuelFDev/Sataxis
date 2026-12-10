import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { ActionExecutionMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { actionExecutionDeleteConfirmation } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { deleteSysGroup } from '../api/sysGroupsRepository';
import type { SysGroup } from '../sysGroupTypes';

export function useSysGroupDelete(mode: ActionExecutionMode | undefined, requiredApprovalCount = 0) {
  const [isDeleting, setIsDeleting] = useState(false);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'SysGroup', operationType: 'Delete' });

  const handleDelete = useCallback(async (item: SysGroup) => {
    if (!mode || !reasonPolicy.isReady || !reasonPolicy.operationReasonMode || item.isSystemGroup || item.deletionPending
      || (item.governedOperations ?? []).some(hasActiveGovernedOperationWork)) return false;
    const confirmation = actionExecutionDeleteConfirmation(
      {
        mode,
        requiredApprovalCount,
        isGoverned: mode === 'Governed',
        requiresApproval: mode === 'Governed' && requiredApprovalCount > 0,
      },
      `el grupo de acceso ${item.name || item.code}`,
      'El grupo dejará de otorgar sus roles cuando la baja quede aplicada; las relaciones se conservarán para trazabilidad.',
    );
    const reason = await confirmOperationReason('edit', {
      mode: reasonPolicy.operationReasonMode,
      requiredByApproval: reasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: 'Eliminar grupo de acceso',
      message: confirmation.message,
      confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
    });
    if (reason === null) return false;

    setIsDeleting(true);
    try {
      const result = await runTrackedOperation(
        deleteSysGroup(item.id, reason.trim() || null),
        {
          kind: 'sysGroup',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name || item.code,
          errorTitle: 'No se pudo eliminar el grupo de acceso',
        },
      );
      if (result === false) return false;
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.sysGroups.keys.domain,
        refetchType: 'active',
      });
      return true;
    } finally {
      setIsDeleting(false);
    }
  }, [mode, queryClient, requiredApprovalCount, reasonPolicy, runTrackedOperation]);

  return { handleDelete, isDeleting };
}
