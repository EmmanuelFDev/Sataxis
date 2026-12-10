import { useResourcePermission } from '@/features/auth/AuthContext';

export function useAgileConfigurationPermissions() {
  const read = useResourcePermission('AgileRole.Read');
  const create = useResourcePermission('AgileRole.AssignStructureRole');
  const activate = useResourcePermission('AgileRole.ActivateStructureRole');
  const deactivate = useResourcePermission('AgileRole.DeactivateStructureRole');
  const validity = useResourcePermission('AgileRole.UpdateStructureRoleValidity');
  const composition = useResourcePermission('AgileRole.ChangeTechnicalComposition');
  const remove = useResourcePermission('AgileRole.RemoveStructureRole');
  return { read, create, update: validity || composition, activate, deactivate, delete: remove, validity, composition };
}
