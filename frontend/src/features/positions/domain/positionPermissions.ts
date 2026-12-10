import { useResourcePermission } from '@/features/auth/AuthContext';

export function canCreatePositionDraft(permissions: { read: boolean; create: boolean; addLaborRole: boolean },
  laborRoleIds: readonly string[]): boolean {
  return permissions.read && permissions.create && (laborRoleIds.length === 0 || permissions.addLaborRole);
}

export function usePositionPermissions() {
  const updateAttributes = useResourcePermission('Position.UpdateAttributes');
  const activate = useResourcePermission('Position.Activate');
  const deactivate = useResourcePermission('Position.Deactivate');
  const addLaborRole = useResourcePermission('Position.AddLaborRole');
  const removeLaborRole = useResourcePermission('Position.RemoveLaborRole');
  return {
    read: useResourcePermission('Position.Read'),
    create: useResourcePermission('Position.Create'),
    updateAttributes,
    activate,
    deactivate,
    delete: useResourcePermission('Position.Delete'),
    addLaborRole,
    removeLaborRole,
    edit: updateAttributes || activate || deactivate || addLaborRole || removeLaborRole,
  };
}
