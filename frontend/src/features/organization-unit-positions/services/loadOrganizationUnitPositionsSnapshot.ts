import {
  getOrganizationUnitPositionEditorSnapshot,
} from '../api/organizationUnitPositionsRepository';
import type {
  OrganizationUnitPositionsSnapshot,
  PersistedOrganizationUnitPosition,
} from '@/features/organization-units/domain/organizationUnitPositionsEditorTypes';
import type { OrganizationUnitPositionEditorSnapshotDto } from '../api/organizationUnitPositionSchemas';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

export interface LoadedOrganizationUnitPositionsSnapshotResult {
  snapshot: OrganizationUnitPositionsSnapshot;
  positionItems: ListSelectorItem[];
}

export async function loadOrganizationUnitPositionsSnapshot(
  organizationUnitId: string, signal?: AbortSignal
): Promise<LoadedOrganizationUnitPositionsSnapshotResult> {
  if (!organizationUnitId) {
    return {
      snapshot: {
        selectedPositionIds: [],
        additionalRoleIdsByPositionId: {},
        relationsByPositionId: {},
      },
      positionItems: [],
    };
  }

  return mapOrganizationUnitPositionsSnapshot(await getOrganizationUnitPositionEditorSnapshot(organizationUnitId, signal));
}

export function mapOrganizationUnitPositionsSnapshot(response: OrganizationUnitPositionEditorSnapshotDto): LoadedOrganizationUnitPositionsSnapshotResult {
  const relationsByPositionId: Record<string, PersistedOrganizationUnitPosition> = {};
  const additionalRoleIdsByPositionId: Record<string, string[]> = {};

  for (const position of response.positions) {
    const positionId = String(position.positionId);
    const laborRoles = position.laborRoles.map(role => ({
      laborRoleId: String(role.laborRoleId),
      code: role.code,
      name: role.name,
      deletionTaskId: role.deletionTaskId,
      governedOperations: role.governedOperations,
    }));
    const assignedRoleIds = laborRoles.map(role => role.laborRoleId).sort();
    const pendingRoleIds = laborRoles
      .filter(role => role.deletionTaskId
        || role.governedOperations.some(hasActiveGovernedOperationWork))
      .map(role => role.laborRoleId)
      .sort();
    additionalRoleIdsByPositionId[positionId] = assignedRoleIds;
    relationsByPositionId[positionId] = {
      relationId: String(position.id),
      rowVersion: position.rowVersion,
      positionId,
      laborRoleIds: assignedRoleIds,
      pendingLaborRoleIds: pendingRoleIds,
      deletionPending: position.deletionPending,
      governedOperations: position.governedOperations,
      laborRoles,
    };
  }

  const selectedPositionIds = Object.keys(relationsByPositionId).sort();
  const positionItems: ListSelectorItem[] = response.positions.map(position => ({
    id: String(position.positionId),
    name: position.positionName,
    secondaryText: position.positionCode || 'Posición laboral',
    category: 'Posición',
  }));

  return {
    snapshot: {
      selectedPositionIds,
      additionalRoleIdsByPositionId,
      relationsByPositionId,
    },
    positionItems,
  };
}
