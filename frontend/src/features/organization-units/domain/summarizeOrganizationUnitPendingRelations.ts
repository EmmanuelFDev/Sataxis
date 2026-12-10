import type { PersistedOrganizationUnitPosition } from './organizationUnitPositionsEditorTypes';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';

export function summarizeOrganizationUnitPendingRelations(
  relations: Record<string, PersistedOrganizationUnitPosition> = {},
) {
  const pendingPositionIds = new Set<string>();
  const pendingRoleIdsByPosition = new Map<string, Set<string>>();

  for (const relation of Object.values(relations)) {
    if (relation.deletionPending
      || (relation.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
      pendingPositionIds.add(relation.positionId);
    }
    const roleIds = pendingRoleIdsByPosition.get(relation.positionId) ?? new Set<string>();
    relation.pendingLaborRoleIds.forEach((id) => roleIds.add(id));
    (relation.laborRoles ?? [])
      .filter(role => (role.governedOperations ?? []).some(hasActiveGovernedOperationWork))
      .forEach(role => roleIds.add(role.laborRoleId));
    pendingRoleIdsByPosition.set(relation.positionId, roleIds);
  }

  return {
    pendingPositionUnassignmentsCount: pendingPositionIds.size,
    pendingAdditionalRoleRemovalsCount: Array.from(pendingRoleIdsByPosition.values())
      .reduce((count, ids) => count + ids.size, 0),
  };
}
