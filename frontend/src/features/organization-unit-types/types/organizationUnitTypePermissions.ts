import { useResourcePermission } from '@/features/auth/AuthContext';

export function useOrganizationUnitTypePermissions() {
  return {
    read: useResourcePermission('OrganizationUnitType.Read'),
    create: useResourcePermission('OrganizationUnitType.Create'),
    update: useResourcePermission('OrganizationUnitType.UpdateAttributes'),
    activate: useResourcePermission('OrganizationUnitType.Activate'),
    deactivate: useResourcePermission('OrganizationUnitType.Deactivate'),
    delete: useResourcePermission('OrganizationUnitType.Delete'),
  };
}
