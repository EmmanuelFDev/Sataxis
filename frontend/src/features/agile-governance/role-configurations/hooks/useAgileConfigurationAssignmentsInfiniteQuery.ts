import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { createElement, useCallback } from 'react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { useAssignmentValidityBoundary } from '@/features/persons/shared/useAssignmentValidityBoundary';
import { GOVERNED_OPERATION_FALLBACK_INTERVAL_MS } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import { agileAssignmentBoundaries, agileAssignmentDisplayStatus } from '../../assignments/domain/agileAssignmentDisplayStatus';
import { agileAssignmentDetails, agileAssignmentEffectiveDetails } from '../../assignments/domain/agileAssignmentPresentation';
import { listAgileConfigurationAssignments } from '../api/agileConfigurationAssignmentsRepository';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

export function mapAgileConfigurationAssignmentToSelectorItem(
  item: PersonAgileRoleAssignmentItem,
  timeZone: string,
): ListSelectorItem {
  const status = agileAssignmentDisplayStatus(item);
  return {
    id: String(item.id),
    name: item.personName || item.email || item.employeeNumber,
    secondaryText: [
      item.employeeNumber,
      item.email,
      agileAssignmentDetails(item, timeZone),
      agileAssignmentEffectiveDetails(item, timeZone),
    ].filter(Boolean).join(' · '),
    category: 'Identidad',
    statusIndicator: status ? createElement(StatusIndicatorPill, { value: status, minimal: false, hideWhenActive: true }) : undefined,
    navigationTargets: [entityNavigationTarget('person', item.personId)],
  };
}

export function useAgileConfigurationAssignmentsInfiniteQuery(
  agileRoleId: EntityId,
  structureType: AgileStructureKind,
  structureId: EntityId,
  search: string,
) {
  const timeZone = useDisplayTimeZone();
  const mapToSelectorItem = useCallback(
    (item: PersonAgileRoleAssignmentItem): ListSelectorItem => (
      mapAgileConfigurationAssignmentToSelectorItem(item, timeZone)
    ),
    [timeZone],
  );

  const query = useSelectorAppendQuery<PersonAgileRoleAssignmentItem, ListSelectorItem>({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.personAgileRoleAssignments.keys.list,
      'configuration',
      String(agileRoleId),
      structureType,
      String(structureId),
    ],
    fetchPage: (page, size, query, signal) => listAgileConfigurationAssignments(
      agileRoleId,
      structureType,
      structureId,
      page,
      size,
      query, signal
    ),
    mapToSelectorItem,
    pageSize: 20,
    search,
    staleTime: DOMAIN_QUERIES.personAgileRoleAssignments.list.staleTime,
    gcTime: DOMAIN_QUERIES.personAgileRoleAssignments.list.gcTime,
    live: {
      meta: withAgilePopulationDependencies('PersonAgileRoleAssignment', governedOperationPagedRefreshQueryMeta<
        PersonAgileRoleAssignmentItem,
        SelectorPagedResult<PersonAgileRoleAssignmentItem>
      >('PersonAgileRoleAssignment')),
      refetchInterval: page => page?.items.some(item => item.status.toLowerCase().startsWith('pendiente'))
        ? GOVERNED_OPERATION_FALLBACK_INTERVAL_MS
        : false,
    },
  });
  useAssignmentValidityBoundary(query.data.flatMap(agileAssignmentBoundaries), () => {
    void query.refetch();
  });
  return query;
}
