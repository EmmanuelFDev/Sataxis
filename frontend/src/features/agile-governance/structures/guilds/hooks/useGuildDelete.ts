import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { requestAgileActionReason } from '../../../shared/dialogs/requestAgileActionReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { deleteGuild } from '../api/guildsRepository';

export function useGuildDelete(onDeleted?: (id: EntityId) => void) {
  const [pendingId, setPendingId] = useState<EntityId | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'AgileGuild', operationType: 'Delete' });

  const handleDelete = useCallback(
    async (item: { id: EntityId; name: string }) => {
    const policy = combineOperationReasonPolicies([reasonPolicy]);
    if (!policy) return false;
    const reason = await requestAgileActionReason(
        `¿Eliminar la Guild “${item.name}”? Al aplicarse, se cerrarán sus asignaciones y configuraciones de Roles Agile.`,
      'Eliminar Guild', 'Eliminar', policy, 'danger',
      );

      if (reason === null) return false;

      setPendingId(item.id);
      try {
        const result = await runTrackedOperation(deleteGuild(item.id, reason), {
          kind: 'guild',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: item.name,
          errorTitle: 'Error al eliminar la Guild',
        });

        if (result === false) return false;

        await queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.agileStructures.keys.domain,
        });

        await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
        onDeleted?.(item.id);
        return true;
      } finally {
        setPendingId(null);
      }
    },
    [onDeleted, queryClient, reasonPolicy, runTrackedOperation],
  );

  return { handleDelete, pendingId };
}
