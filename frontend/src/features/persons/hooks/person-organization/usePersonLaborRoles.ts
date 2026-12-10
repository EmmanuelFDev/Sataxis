import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { combineGovernedOperationQueryMeta, governedOperationArrayRefreshQueryMeta, governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import {
  getPersonLaborRoles,
  type PersonLaborRoleAssignment,
} from '../../api/personOrganizationRepository';
import { useAssignmentValidityBoundary } from '../../shared/useAssignmentValidityBoundary';
import { useAssignPersonLaborRole } from './useAssignPersonLaborRole';
import { useRemovePersonLaborRole } from './useRemovePersonLaborRole';

export interface UsePersonLaborRolesOptions {
  enabled?: boolean;
}

/**
 * Hook de consulta para roles laborales asignados a una Persona (SRP: Query).
 * Para mutaciones desacopladas, utilizar useAssignPersonLaborRole y useRemovePersonLaborRole.
 */
export function usePersonLaborRoles(
  personId: EntityId | null | undefined,
  { enabled = true }: UsePersonLaborRolesOptions = {},
) {
  const queryKey = DOMAIN_QUERIES.persons.keys.laborRoles(personId ?? '');
  const queryClient = useQueryClient();

  const query = useQuery<PersonLaborRoleAssignment[]>({
    queryKey,
    queryFn: ({ signal }) => getPersonLaborRoles(personId!, signal),
    enabled: Boolean(personId && enabled),
    ...DOMAIN_QUERIES.persons.laborRoles,
    meta: combineGovernedOperationQueryMeta(
      governedOperationArrayRefreshQueryMeta<PersonLaborRoleAssignment>(
        'PersonAdditionalLaborRoleAssignment', 'OrganizationUnitPositionLaborRole', 'PositionLaborRole',
      ),
      governedRelatedCollectionQueryMeta('Person', personId),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      (currentQuery.state.data ?? []).flatMap(assignment => assignment.governedOperations),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      (currentQuery.state.data ?? []).flatMap(assignment => assignment.governedOperations),
    ),
    refetchIntervalInBackground: false,
  });

  useAssignmentValidityBoundary((query.data ?? []).flatMap(item => [item.validFrom, item.validTo]), () => {
    void Promise.all([
      queryClient.invalidateQueries({ queryKey }),
      invalidateOrganizationCatalogs(queryClient, ['persons', 'laborRoles', 'technicalRoles', 'technicalPermissions']),
    ]);
  }, Boolean(personId && enabled));

  const governedOperations = (query.data ?? []).flatMap(assignment => assignment.governedOperations);
  useGovernedTerminalTransition(governedOperations, async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey }),
      invalidateOrganizationCatalogs(queryClient, ['persons', 'laborRoles', 'technicalRoles', 'technicalPermissions']),
    ]);
  });

  // Mutaciones delegadas para compatibilidad con consumidores existentes
  const { assignLaborRole, isAssigning } = useAssignPersonLaborRole(personId);
  const { removeLaborRole, isRemoving } = useRemovePersonLaborRole(personId);

  return {
    assignments: query.data ?? [],
    query,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error,
    refetch: query.refetch,
    // Delegaciones compatibles:
    assignLaborRole,
    removeLaborRole,
    isAssigning,
    isRemoving,
    isBusy: isAssigning || isRemoving,
  };
}

export * from './useAssignPersonLaborRole';
export * from './useRemovePersonLaborRole';

export default usePersonLaborRoles;
