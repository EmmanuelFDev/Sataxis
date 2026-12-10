import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta, governedOperationPagedRefreshQueryMeta, governedRelatedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { PagedResult } from '@/services/api';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { useAssignmentValidityBoundary } from '../../shared/useAssignmentValidityBoundary';
import { agileAssignmentBoundaries } from '@/features/agile-governance/assignments/domain/agileAssignmentDisplayStatus';
import { getPersonAgileAssignments } from '../api/personAgileAssignmentsRepository';
import type { PersonAgileRoleAssignmentItem } from '../domain/personAgileAssignment.types';

export interface UsePersonAgileAssignmentsQueryOptions {
  enabled?: boolean;
}

export function usePersonAgileAssignmentsQuery(
  personId?: EntityId | null,
  options?: UsePersonAgileAssignmentsQueryOptions,
) {
  const cleanPersonId = personId ? String(personId) : '';
  const isEnabled = Boolean(cleanPersonId) && (options?.enabled ?? true);
  const queryClient = useQueryClient();
  const queryKey = DOMAIN_QUERIES.personAgileRoleAssignments.keys.byPerson(cleanPersonId);

  const query = useQuery({
    queryKey,
    queryFn: ({ signal }) => getPersonAgileAssignments(cleanPersonId, signal),
    enabled: isEnabled,
    meta: combineGovernedOperationQueryMeta(
      governedOperationPagedRefreshQueryMeta<
        PersonAgileRoleAssignmentItem, PagedResult<PersonAgileRoleAssignmentItem>
      >('PersonAgileRoleAssignment'),
      governedRelatedCollectionQueryMeta('Person', cleanPersonId),
      governedOperationDependencyRefreshQueryMeta('AgileRole', 'AgileStructureRoleConfiguration', 'Tribe', 'Squad', 'Chapter', 'Guild'),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(item => item.governedOperations ?? []),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(item => item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  const assignments: PersonAgileRoleAssignmentItem[] = query.data?.items ?? [];
  useAssignmentValidityBoundary(assignments.flatMap(agileAssignmentBoundaries), () => {
    void Promise.all([
      queryClient.invalidateQueries({ queryKey }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessExclusions(cleanPersonId) }),
      invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']),
    ]);
  }, isEnabled);
  const governedOperations = assignments.flatMap(item => item.governedOperations ?? []);
  useGovernedTerminalTransition(governedOperations, async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey }),
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.accessExclusions(cleanPersonId) }),
      invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']),
    ]);
  });

  return {
    assignments,
    total: query.data?.total ?? assignments.length,
    isLoading: query.isLoading,
    isError: query.isError,
    error: query.error,
    refetch: query.refetch,
  };
}
