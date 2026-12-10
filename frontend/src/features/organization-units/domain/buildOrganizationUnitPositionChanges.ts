import {
  areRoleIdsEqual,
  normalizeIds,
  type OrganizationUnitPositionsSnapshot,
} from './organizationUnitPositionsEditorTypes';

export interface RelationToCreate {
  positionId: string;
  roleIds: string[];
}

export interface RoleToUpdate {
  positionId: string;
  relationId: string;
  roleIds: string[];
}

export interface RelationToDelete {
  positionId: string;
  relationId: string;
}

export interface OrganizationUnitPositionChangesPlan {
  relationsToCreate: RelationToCreate[];
  rolesToUpdate: RoleToUpdate[];
  relationsToDelete: RelationToDelete[];
  hasChanges: boolean;
}

export function buildOrganizationUnitPositionChanges(
  initialSnapshot: OrganizationUnitPositionsSnapshot,
  desiredState: {
    selectedPositionIds: string[];
    additionalRoleIdsByPositionId: Record<string, string[]>;
  },
): OrganizationUnitPositionChangesPlan {
  const initialIds = new Set(initialSnapshot.selectedPositionIds);
  const desiredIds = new Set(desiredState.selectedPositionIds);

  const addedPositionIds = normalizeIds(
    [...desiredIds].filter((id) => !initialIds.has(id)),
  );
  const removedPositionIds = normalizeIds(
    [...initialIds].filter((id) => !desiredIds.has(id)),
  );
  const retainedPositionIds = normalizeIds(
    [...desiredIds].filter((id) => initialIds.has(id)),
  );

  // 1. Relaciones nuevas a crear
  const relationsToCreate: RelationToCreate[] = addedPositionIds.map((positionId) => ({
    positionId,
    roleIds: normalizeIds(desiredState.additionalRoleIdsByPositionId[positionId] ?? []),
  }));

  // 2. Roles a actualizar en relaciones existentes (solo si no están en deletionPending y los roles cambiaron)
  const rolesToUpdate: RoleToUpdate[] = [];
  for (const positionId of retainedPositionIds) {
    const relation = initialSnapshot.relationsByPositionId[positionId];
    if (!relation) continue;

    // Regla: No actualizar roles de relaciones con desasignación pendiente
    if (relation.deletionPending) continue;

    const previousRoles = initialSnapshot.additionalRoleIdsByPositionId[positionId] ?? [];
    const targetRoles = desiredState.additionalRoleIdsByPositionId[positionId] ?? [];

    if (!areRoleIdsEqual(previousRoles, targetRoles)) {
      rolesToUpdate.push({
        positionId,
        relationId: relation.relationId,
        roleIds: normalizeIds(targetRoles),
      });
    }
  }

  // 3. Relaciones a eliminar (solo si no tienen ya deletionPending)
  const relationsToDelete: RelationToDelete[] = [];
  for (const positionId of removedPositionIds) {
    const relation = initialSnapshot.relationsByPositionId[positionId];
    if (!relation) continue;

    // Regla: No eliminar relaciones que ya tienen deletionPending
    if (relation.deletionPending) continue;

    relationsToDelete.push({
      positionId,
      relationId: relation.relationId,
    });
  }

  const hasChanges =
    relationsToCreate.length > 0 ||
    rolesToUpdate.length > 0 ||
    relationsToDelete.length > 0;

  return {
    relationsToCreate,
    rolesToUpdate,
    relationsToDelete,
    hasChanges,
  };
}
