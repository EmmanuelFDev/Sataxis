import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';
import { hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { canToggleConfiguredStatus } from '@/shared/status/configuredStatus';
import type { AgileStatus } from '../domain/agileCommon.types';
import { requestAgileActionReason } from '../dialogs/requestAgileActionReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';

interface AgileStatusItem {
  id: EntityId;
  name?: string;
  agileRoleName?: string;
  structureName?: string;
  status: AgileStatus;
  governedOperations: GovernedOperationSummary[];
}

function resolveAgileToastKind(entityType: string, activateOperation: string): EntityListNavigationKind {
  if (activateOperation === 'ActivateStructureRole') return 'roleConfiguration';
  switch (entityType) {
    case 'AgileTribe': return 'tribe';
    case 'AgileSquad': return 'squad';
    case 'AgileChapter': return 'chapter';
    case 'AgileGuild': return 'guild';
    default: return 'agileRole';
  }
}

export function useAgileStatusMutation<T extends AgileStatusItem>({
  changeStatus,
  label,
  entityType,
  activateOperation = 'Activate',
  deactivateOperation = 'Deactivate',
  queryKeys,
}: {
  changeStatus: (item: T, status: AgileStatus, reason: string) => Promise<AgileStatusItem>;
  label: (item: T) => string;
  entityType: string;
  activateOperation?: string;
  deactivateOperation?: string;
  queryKeys: readonly (readonly unknown[])[];
}) {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const [pendingId, setPendingId] = useState<EntityId | null>(null);
  const busy = useRef(false);
  const activatePolicy = useActionExecutionPolicy({ entityType, operationType: activateOperation });
  const deactivatePolicy = useActionExecutionPolicy({ entityType, operationType: deactivateOperation });
  const toastKind = resolveAgileToastKind(entityType, activateOperation);

  const handleToggle = useCallback(async (item: T) => {
    if (busy.current || !canToggleConfiguredStatus(item.status)
      || item.governedOperations.some(hasActiveGovernedOperationWork)) return false;
    const activate = item.status === 'Inactivo';
    const status: AgileStatus = activate ? 'Activo' : 'Inactivo';
    const entity = label(item);
    const itemLabel = item.name?.trim()
      || (item.agileRoleName && item.structureName ? `${item.agileRoleName} · ${item.structureName}` : undefined)
      || entity;
    const policy = combineOperationReasonPolicies([activate ? activatePolicy : deactivatePolicy]);
    if (!policy) return false;
    busy.current = true;
    setPendingId(item.id);
    try {
      const reason = await requestAgileActionReason(
        `¿${activate ? 'Activar' : 'Desactivar'} ${entity}?`,
        `${activate ? 'Activar' : 'Desactivar'} ${entity}`,
        activate ? 'Activar' : 'Desactivar',
        policy,
      );
      if (reason === null) return false;
      const result = await runTrackedOperation(
        changeStatus(item, status, reason),
        {
          kind: toastKind,
          action: activate ? 'activate' : 'deactivate',
          entityId: String(item.id),
          itemLabel,
          errorTitle: `Error al cambiar el estado de ${entity}`,
        },
      );
      if (result === false) return false;
      const governed = result.governedOperations.some(hasActiveGovernedOperationWork);
      await Promise.all(queryKeys.map(queryKey => queryClient.invalidateQueries({
        queryKey,
        refetchType: 'active',
      })));
      await invalidateOrganizationCatalogs(
        queryClient,
        ['persons', 'agile', 'technicalRoles', 'technicalPermissions'],
        governed ? 'none' : 'active',
      );
      return true;
    } catch {
      return false;
    } finally {
      busy.current = false;
      setPendingId(null);
    }
  }, [activatePolicy, changeStatus, deactivatePolicy, label, queryClient, queryKeys, runTrackedOperation, toastKind]);

  return { handleToggle, pendingId };
}
