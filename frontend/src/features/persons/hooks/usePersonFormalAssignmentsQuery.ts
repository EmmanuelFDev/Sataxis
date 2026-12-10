import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import {
  combineGovernedOperationQueryMeta,
  governedOperationRefreshQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { GovernedEntityRecord } from '@/shared/governed-operations/governedEntityState';
import { loadPersonFormalAssignments } from '../api/peopleRepository';
import type {
  PersonAdditionalLaborRoleAssignmentDetail,
  PersonFormalAssignments,
  PersonOrganizationalAssignmentDetail,
} from '../api/personFormalAssignmentsSchemas';

export function formalAssignmentOperations(
  snapshot: PersonFormalAssignments | undefined,
): GovernedOperationSummary[] {
  return [
    ...(snapshot?.organizationalAssignments ?? []),
    ...(snapshot?.laborRoleAssignments ?? []),
  ].flatMap(assignment => assignment.governedOperations ?? []);
}

export function personFormalAssignmentsFallbackInterval(
  snapshot: PersonFormalAssignments | undefined,
): number | false {
  return governedOperationFallbackInterval(formalAssignmentOperations(snapshot));
}

export function usePersonFormalAssignmentsQuery(personId: string | null | undefined) {
  return useQuery({
    queryKey: personId
      ? DOMAIN_QUERIES.persons.keys.formalAssignments(personId)
      : [...DOMAIN_QUERIES.persons.keys.domain, 'item', null, 'formal-assignments'],
    queryFn: ({ signal }) => loadPersonFormalAssignments(personId!, signal),
    enabled: Boolean(personId),
    staleTime: 0,
    gcTime: 0,
    meta: combineGovernedOperationQueryMeta(
      governedOperationRefreshQueryMeta<PersonFormalAssignments, GovernedEntityRecord>(
        ['Person'], () => [{ id: personId }], 'item',
      ),
      governedOperationRefreshQueryMeta<
        PersonFormalAssignments,
        PersonOrganizationalAssignmentDetail
      >(
        ['PersonOrganizationalAssignment'],
        data => data.organizationalAssignments,
      ),
      governedOperationRefreshQueryMeta<
        PersonFormalAssignments,
        PersonAdditionalLaborRoleAssignmentDetail
      >(
        ['PersonAdditionalLaborRoleAssignment'],
        data => data.laborRoleAssignments,
      ),
    ),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      formalAssignmentOperations(currentQuery.state.data),
    ),
    refetchInterval: currentQuery => personFormalAssignmentsFallbackInterval(
      currentQuery.state.data,
    ),
    refetchIntervalInBackground: false,
    refetchOnWindowFocus: false,
  });
}
