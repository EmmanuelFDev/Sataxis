import type { EntityId } from '@/shared/entityId';
import {
  usePersonOrganizationalAssignments,
  type UsePersonOrganizationalAssignmentsOptions,
} from './person-organization/usePersonOrganizationalAssignments';
import {
  usePersonLaborRoles,
  type UsePersonLaborRolesOptions,
} from './person-organization/usePersonLaborRoles';

export type UsePersonOrganizationOptions = UsePersonOrganizationalAssignmentsOptions & UsePersonLaborRolesOptions;

/**
 * Fachada liviana para la organización de la persona.
 * Delega completamente en usePersonOrganizationalAssignments y usePersonLaborRoles.
 */
export function usePersonOrganization(
  personId: EntityId | null | undefined,
  options: UsePersonOrganizationOptions = {},
) {
  const organization = usePersonOrganizationalAssignments(personId, options);
  const laborRoles = usePersonLaborRoles(personId, options);

  return {
    organization,
    laborRoles,
    // Delegaciones compatibles:
    organizationalAssignments: organization.assignments,
    laborRolesList: laborRoles.assignments,
    isLoading: organization.isLoading || laborRoles.isLoading,
    isFetching: organization.isFetching || laborRoles.isFetching,
    error: organization.error || laborRoles.error,
    handleAssignPosition: organization.assignPosition,
    handleMovePosition: (assignment: { id?: EntityId }, targetOrgUnitPositionId: string, effectiveAt: string) =>
      organization.movePosition({
        assignmentId: assignment.id ?? '',
        organizationUnitPositionId: targetOrgUnitPositionId,
        effectiveAt,
      }),
    handleClosePosition: (assignment: { id?: EntityId }, effectiveAt: string) =>
      organization.closePosition({
        assignmentId: assignment.id ?? '',
        effectiveAt,
      }),
    handleMakePrimary: (assignment: { id?: EntityId }, effectiveAt: string) =>
      organization.makePrimary({
        assignmentId: assignment.id ?? '',
        effectiveAt,
      }),
    handleCancelFuture: (assignment: { id?: EntityId }) =>
      organization.cancelFuture(assignment.id ?? ''),
    handleAssignLaborRole: laborRoles.assignLaborRole,
    handleRemoveLaborRole: (assignment: { id?: EntityId }) =>
      laborRoles.removeLaborRole(assignment.id ?? ''),
    isBusy: organization.isBusy || laborRoles.isBusy,
  };
}

export * from './person-organization/usePersonOrganizationalAssignments';
export * from './person-organization/usePersonLaborRoles';
