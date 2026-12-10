import { useGrantedResourcePermissions, useResourcePermission } from '@/features/auth/AuthContext';
import { useCatalogPermissions } from '@/features/auth/useCatalogPermissions';

export function usePersonPermissions() {
  const catalog = useCatalogPermissions('Person');
  const addRole = useResourcePermission('Person.AddAdditionalLaborRole');
  const removeRole = useResourcePermission('Person.RemoveAdditionalLaborRole');
  const assign = useResourcePermission('Person.AssignOrganizationalPosition');
  const move = useResourcePermission('Person.MoveOrganizationalPosition');
  const removeAssignment = useResourcePermission('Person.RemoveOrganizationalAssignment');
  const makePrimary = useResourcePermission('Person.UpdatePrimaryOrganizationalPosition');
  const cancelSchedule = useResourcePermission('Person.CancelOrganizationalSchedule');
  const synchronize = useResourcePermission('Person.SynchronizeAccess');
  const manageExclusions = useResourcePermission('Person.ManageAccessExclusions');
  const grants = useGrantedResourcePermissions();
  const canEditRelated = grants?.some(key => /^Person.(AssignAgileRoleIn|ExtendAgileAssignmentIn|RemoveAgileAssignmentIn)/.test(key)
    || /^Account.(Create|Update|Activate|Deactivate|Delete|Synchronize|ManageRecipients)/.test(key)) === true;
  return {
    ...catalog, addRole, removeRole, assign, move, removeAssignment, makePrimary, cancelSchedule,
    synchronize, manageExclusions,
    edit: catalog.update || catalog.activate || catalog.deactivate || addRole || removeRole || assign
      || move || removeAssignment || makePrimary || cancelSchedule || synchronize || manageExclusions || canEditRelated,
  };
}
