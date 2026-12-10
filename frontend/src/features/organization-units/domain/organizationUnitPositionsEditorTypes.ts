import type { OrganizationUnitFormState } from './organizationUnitFormSchema';
import {
  hasActiveGovernedOperationWork,
  type GovernedOperationSummary,
} from '@/shared/governed-operations/governedOperationSchema';

export interface OrganizationUnitEditorState {
  general: OrganizationUnitFormState;
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
}

export type PositionAssignmentStatus =
  | 'assigned'
  | 'unassignment-pending'
  | 'unassignment-rejected';

export interface PersistedOrganizationUnitPosition {
  relationId: string;
  rowVersion: string;
  positionId: string;
  laborRoleIds: string[];
  pendingLaborRoleIds: string[];
  deletionPending: boolean;
  governedOperations?: GovernedOperationSummary[];
  laborRoles?: PersistedOrganizationUnitPositionLaborRole[];
}

export interface PersistedOrganizationUnitPositionLaborRole {
  laborRoleId: string;
  code: string;
  name: string;
  deletionTaskId: string | null;
  governedOperations?: GovernedOperationSummary[];
}

export function hasPendingOrganizationUnitPositionOperation(
  relation: PersistedOrganizationUnitPosition | undefined,
): boolean {
  return Boolean(relation && (
    relation.deletionPending
    || (relation.governedOperations ?? []).some(hasActiveGovernedOperationWork)
    || (relation.laborRoles ?? []).some(role =>
      Boolean(role.deletionTaskId)
      || (role.governedOperations ?? []).some(hasActiveGovernedOperationWork))
  ));
}

export interface OrganizationUnitPositionsSnapshot {
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
  relationsByPositionId: Record<string, PersistedOrganizationUnitPosition>;
}

export function overlayOrganizationUnitPositionGovernance(
  baseline: Record<string, PersistedOrganizationUnitPosition>,
  remote: Record<string, PersistedOrganizationUnitPosition>,
): Record<string, PersistedOrganizationUnitPosition> {
  return Object.fromEntries(Object.entries(baseline).map(([positionId, relation]) => {
    const current = remote[positionId];
    if (!current || current.relationId !== relation.relationId) {
      return [positionId, relation];
    }
    return [positionId, {
      ...relation,
      deletionPending: current.deletionPending,
      pendingLaborRoleIds: current.pendingLaborRoleIds,
      governedOperations: current.governedOperations ?? [],
      laborRoles: current.laborRoles ?? [],
    }];
  }));
}

export function computeOrganizationUnitPositionsSnapshotKey(snapshot: OrganizationUnitPositionsSnapshot): string {
  return JSON.stringify({
    selectedPositionIds: [...snapshot.selectedPositionIds].sort(),
    roles: Object.entries(snapshot.additionalRoleIdsByPositionId)
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([positionId, roleIds]) => [
        positionId,
        [...roleIds].sort(),
      ]),
    relations: Object.values(snapshot.relationsByPositionId)
      .sort((a, b) => a.positionId.localeCompare(b.positionId))
      .map((relation) => ({
        relationId: relation.relationId,
        rowVersion: relation.rowVersion,
        positionId: relation.positionId,
        deletionPending: relation.deletionPending,
        pendingLaborRoleIds: [...relation.pendingLaborRoleIds].sort(),
        governedOperations: (relation.governedOperations ?? []).map(operation => ({
          taskId: operation.taskId,
          presentationState: operation.presentationState,
          isPending: operation.isPending,
          activeChildren: operation.childSummary.active,
        })),
        laborRoles: (relation.laborRoles ?? [])
          .map(role => ({
            laborRoleId: role.laborRoleId,
            deletionTaskId: role.deletionTaskId,
            governedOperations: (role.governedOperations ?? []).map(operation => ({
              taskId: operation.taskId,
              presentationState: operation.presentationState,
              isPending: operation.isPending,
              activeChildren: operation.childSummary.active,
            })),
          }))
          .sort((a, b) => a.laborRoleId.localeCompare(b.laborRoleId)),
      })),
  });
}

export function normalizeIds(ids: string[]): string[] {
  return [...new Set(ids)].sort();
}

export function areRoleIdsEqual(left: string[] = [], right: string[] = []): boolean {
  const normLeft = normalizeIds(left);
  const normRight = normalizeIds(right);
  if (normLeft.length !== normRight.length) return false;
  return normLeft.every((id, idx) => id === normRight[idx]);
}

export function arePositionAssignmentsEqual(
  initialSnapshot: OrganizationUnitPositionsSnapshot,
  currentState: {
    selectedPositionIds: string[];
    additionalRoleIdsByPositionId: Record<string, string[]>;
  },
): boolean {
  const initialNorm = normalizeIds(initialSnapshot.selectedPositionIds);
  const currentNorm = normalizeIds(currentState.selectedPositionIds);

  if (initialNorm.length !== currentNorm.length) return false;
  const samePositions = initialNorm.every((id, idx) => id === currentNorm[idx]);
  if (!samePositions) return false;

  // Solo comparar roles de las posiciones actualmente seleccionadas
  for (const positionId of currentNorm) {
    const initialRoles = initialSnapshot.additionalRoleIdsByPositionId[positionId] ?? [];
    const currentRoles = currentState.additionalRoleIdsByPositionId[positionId] ?? [];
    if (!areRoleIdsEqual(initialRoles, currentRoles)) {
      return false;
    }
  }

  return true;
}

export function getPositionSecondaryText(
  position: { code?: string; name?: string } | undefined,
  roleIds: string[] = [],
  persistedRelation?: PersistedOrganizationUnitPosition,
): string {
  const codePrefix = position?.code ? `${position.code} · ` : '';
  const roleCount = roleIds.length;
  const roleText = roleCount === 0
    ? 'Sin roles adicionales'
    : roleCount === 1
      ? '1 rol adicional'
      : `${roleCount} roles adicionales`;

  const commonPending = (persistedRelation?.governedOperations ?? [])
    .some(hasActiveGovernedOperationWork)
    || (persistedRelation?.laborRoles ?? [])
      .some(role => (role.governedOperations ?? []).some(hasActiveGovernedOperationWork));
  const pendingSuffix = commonPending
    ? ' · Cambio gobernado pendiente'
    : hasPendingOrganizationUnitPositionOperation(persistedRelation)
      ? ' · Desasignación pendiente'
      : '';

  return `${codePrefix}${roleText}${pendingSuffix}`;
}
