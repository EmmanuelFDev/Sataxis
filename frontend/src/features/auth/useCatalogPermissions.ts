import { useResourcePermission } from './AuthContext';

export function useCatalogPermissions(resource: 'BusinessProcess' | 'CostCenter' | 'OrganizationUnitType'
  | 'OrganizationUnit' | 'LaborRole' | 'Person' | 'AgileTribe' | 'AgileSquad' | 'AgileChapter'
  | 'AgileGuild' | 'AgileRole' | 'Account' | 'BusinessApplication' | 'Connector' | 'TechnicalConnection'
  | 'TechnicalPlatform' | 'TechnicalRole' | 'TechnicalPermission' | 'AccessGovernancePolicy' | 'ActionGovernancePolicy' | 'SoDRule') {
  return {
    read: useResourcePermission(`${resource}.Read`),
    create: useResourcePermission(`${resource}.Create`),
    updateValidity: useResourcePermission(`${resource}.UpdateValidity`),
    update: useResourcePermission(`${resource}.UpdateAttributes`),
    activate: useResourcePermission(`${resource}.Activate`),
    deactivate: useResourcePermission(`${resource}.Deactivate`),
    delete: useResourcePermission(`${resource}.Delete`),
  };
}

type CatalogPermissions = ReturnType<typeof useCatalogPermissions>;
type CatalogItem = { status: string; creationPending?: boolean };

export function canEditCatalogItem(item: Pick<CatalogItem, 'creationPending'>, permissions: CatalogPermissions) {
  return item.creationPending ? permissions.create : permissions.update;
}

export function canChangeCatalogStatus(item: CatalogItem, permissions: CatalogPermissions) {
  return item.creationPending ? permissions.create : item.status === 'Active' ? permissions.deactivate : permissions.activate;
}
