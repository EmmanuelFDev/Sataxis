import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { requestAgileActionReason } from '../../shared/dialogs/requestAgileActionReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { deleteAgileRoleConfiguration } from '../api/agileRoleConfigurationsRepository';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';

export function useAgileRoleConfigurationDelete(onDeleted?: (id: EntityId) => void) {
  const [pendingId, setPendingId] = useState<EntityId | null>(null);
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'AgileRole', operationType: 'RemoveStructureRole' });
  const handleDelete = useCallback(async (item: AgileRoleConfigurationSummary) => {
    const policy = combineOperationReasonPolicies([reasonPolicy]);
    if (!policy) return false;
    const reason = await requestAgileActionReason(
      `¿Retirar “${item.agileRoleName}” de “${item.structureName}”? Sólo se revocarán accesos que no tengan otra justificación vigente.`,
      'Retirar configuración', 'Retirar', policy, 'danger',
    );
    if (reason === null) return false;

    setPendingId(item.id);
    try {
      const result = await runTrackedOperation(
        deleteAgileRoleConfiguration(item.id, item.rowVersion, reason),
        {
          kind: 'roleConfiguration',
          action: 'delete',
          entityId: String(item.id),
          itemLabel: `${item.agileRoleName} · ${item.structureName}`,
          errorTitle: 'Error al retirar la configuración',
        },
      );
      if (result === false) return false;
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoleConfigurations.keys.domain }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileStructures.keys.domain }),
      ]);
      await invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
      onDeleted?.(item.id);
      return true;
    } finally {
      setPendingId(null);
    }
  }, [onDeleted, queryClient, reasonPolicy, runTrackedOperation]);
  return { handleDelete, pendingId };
}
