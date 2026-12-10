import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { requestAgileActionReason } from '../../shared/dialogs/requestAgileActionReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { deleteAgileRole } from '../api/agileRolesRepository';

export function useAgileRoleDelete(onDeleted?: (id: EntityId) => void) {
  const [pendingId, setPendingId] = useState<EntityId | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'Delete' });
  const handleDelete = useCallback(async (item: { id: EntityId; name: string }) => {
    const policy = combineOperationReasonPolicies([reasonPolicy]);
    if (!policy) return false;
    const reason = await requestAgileActionReason(
      `¿Eliminar el Rol Agile “${item.name}”? Al aplicarse, se retirarán sus configuraciones y asignaciones. Esta acción no permite restauración.`,
      'Eliminar Rol Agile', 'Eliminar', policy, 'danger',
    );
    if (reason === null) return false;

    setPendingId(item.id);
    try {
      const result = await runTrackedOperation(deleteAgileRole(item.id, reason), {
        kind: 'agileRole',
        action: 'delete',
        entityId: String(item.id),
        itemLabel: item.name,
        errorTitle: 'Error al eliminar el Rol Agile',
      });
      if (result === false) return false;
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain });
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
      onDeleted?.(item.id);
      return true;
    } finally {
      setPendingId(null);
    }
  }, [onDeleted, queryClient, reasonPolicy, runTrackedOperation]);
  return { handleDelete, pendingId };
}
