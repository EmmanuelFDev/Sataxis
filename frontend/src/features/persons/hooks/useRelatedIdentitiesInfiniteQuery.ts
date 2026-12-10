import { createElement, useCallback } from 'react';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { useRelatedListPendingStates } from '@/shared/governed-operations/useRelatedListPendingStates';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  listRelatedIdentityAssignments,
  type RelatedIdentityAssignmentView,
  type RelatedIdentityScope,
} from '../api/relatedIdentityAssignmentsRepository';
import type { RelatedIdentityAssignment } from '../api/relatedIdentityAssignmentSchemas';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

function formatValidity(
  assignment: RelatedIdentityAssignment,
  timeZone: string,
): string {
  const from = formatUtcInSystemTimeZone(assignment.validFrom, timeZone);
  const to = assignment.validTo
    ? formatUtcInSystemTimeZone(assignment.validTo, timeZone)
    : 'sin vencimiento';
  return `${from} → ${to}`;
}

export function useRelatedIdentitiesInfiniteQuery(
  scope: RelatedIdentityScope,
  search: string,
  view: RelatedIdentityAssignmentView = 'assigned',
  pageSize: number = 20,
  enabled: boolean = true,
) {
  const timeZone = useDisplayTimeZone();
  const mapToSelectorItem = useCallback((assignment: RelatedIdentityAssignment): ListSelectorItem => {
    const personName = `${assignment.person.firstName} ${assignment.person.lastName}`.trim();
    const context = scope.kind === 'organizationUnit'
      ? `Posición: ${assignment.organizationUnitPosition.position?.name ?? 'Sin posición'}`
      : `Unidad: ${assignment.organizationUnitPosition.organizationUnit?.name ?? 'Sin unidad'}`;
    return {
      id: String(assignment.id),
      name: personName || assignment.person.email || assignment.person.employeeNumber,
      secondaryText: [
        assignment.person.employeeNumber,
        context,
        `Vigencia: ${formatValidity(assignment, timeZone)}`,
      ].filter(Boolean).join(' · '),
      category: 'Identidad',
      badge: assignment.isPrimary ? 'Principal' : undefined,
      badgeVariant: assignment.isPrimary ? 'blue' : undefined,
      navigationTargets: [entityNavigationTarget('person', assignment.personId)],
    };
  }, [scope.kind, timeZone]);

  const assignmentsQuery = useSelectorAppendQuery<RelatedIdentityAssignment, ListSelectorItem>({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.persons.keys.list,
      'formal-assignments',
      scope.kind,
      String(scope.id),
      view,
    ],
    fetchPage: (page, size, query, signal) => listRelatedIdentityAssignments(
      scope,
      view,
      page,
      size,
      query, signal
    ),
    mapToSelectorItem,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.persons.list.staleTime,
    gcTime: DOMAIN_QUERIES.persons.list.gcTime,
  });

  const pending = useRelatedListPendingStates('PersonOrganizationalAssignment', assignmentsQuery.data.map(assignment => assignment.id), enabled);
  const items = assignmentsQuery.items.map(item => {
    const operations = pending.byId.get(item.id);
    const status = operations?.length ? createElement(GovernedOperationStatusCell, { operations, readOnly: true }) : undefined;
    return { ...item, statusIndicator: status, compactStatusIndicator: status };
  });

  return {
    ...assignmentsQuery,
    items,
    isLoading: assignmentsQuery.isLoading,
    isError: assignmentsQuery.isError || pending.query.isError,
    error: assignmentsQuery.error ?? pending.query.error,
  };
}
