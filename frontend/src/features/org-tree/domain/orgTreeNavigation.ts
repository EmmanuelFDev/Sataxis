import type { EntityId } from '@/shared/entityId';
import type { NavigateFunction } from 'react-router-dom';

export type OrgTreeEntityDestination =
  | 'persons'
  | 'accounts'
  | 'positions'
  | 'laborroles'
  | 'technicalroles'
  | 'technicalpermissions';

const ORG_TREE_STATE_KEYS: Record<OrgTreeEntityDestination, string> = {
  persons: 'personId',
  accounts: 'accountId',
  positions: 'positionId',
  laborroles: 'laborRoleId',
  technicalroles: 'technicalRoleId',
  technicalpermissions: 'technicalPermissionId',
};

export function orgTreeEntityNavigation(
  destination: OrgTreeEntityDestination,
  id: EntityId,
  mode: 'view' | 'edit' = 'view',
) {
  const stateKey = ORG_TREE_STATE_KEYS[destination];
  return {
    to: `/${destination}`,
    state: {
      [stateKey]: String(id),
      mode,
    },
  } as const;
}

export function orgTreeCatalogNavigation(id?: EntityId) {
  return {
    to: '/organizationunits',
    state: id
      ? { origin: 'org-tree', organizationUnitId: String(id), mode: 'view' as const }
      : { origin: 'org-tree' },
  } as const;
}

/** Navega al catálogo de destino conservando la selección en history.state. */
export function navigateToOrgTreeEntity(
  navigate: NavigateFunction,
  destination: OrgTreeEntityDestination,
  id: EntityId,
  mode: 'view' | 'edit' = 'view',
): void {
  const target = orgTreeEntityNavigation(destination, id, mode);
  navigate(target.to, { state: target.state });
}
