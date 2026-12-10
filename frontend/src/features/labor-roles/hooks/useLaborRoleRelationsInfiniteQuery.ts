import { createElement, useCallback } from 'react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  listLaborRoleRelations,
  type LaborRoleRelatedItem,
  type LaborRoleRelationKind,
} from '../api/laborRoleRelationsRepository';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { governedOperationDependencyRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';

export function useLaborRoleRelationsInfiniteQuery(
  laborRoleId: EntityId,
  kind: LaborRoleRelationKind,
  search: string,
  temporalBucket?: TemporalRelationBucket,
  enabled: boolean = true,
) {
  const mapToSelectorItem = useCallback((item: LaborRoleRelatedItem): ListSelectorItem => ({
    id: String(item.id),
    name: item.name,
    secondaryText: item.secondaryText,
    category: item.kind === 'position'
      ? 'Asignación general'
      : item.kind === 'unit-position'
        ? 'Asignación contextual'
        : 'Identidad',
    badge: item.kind === 'identity'
      ? `${item.originCount ?? 0} ${(item.originCount ?? 0) === 1 ? 'origen' : 'orígenes'}`
      : undefined,
    badgeVariant: item.kind === 'identity' ? 'blue' : undefined,
    statusIndicator: item.kind !== 'identity' && item.status
      ? createElement(StatusIndicatorPill, { value: item.status, minimal: false, hideWhenActive: true })
      : undefined,
    navigationTargets: [
      ...(item.personId ? [entityNavigationTarget('person', item.personId)] : []),
      ...(item.organizationUnitId ? [entityNavigationTarget('organizationUnit', item.organizationUnitId)] : []),
      ...(item.positionId ? [entityNavigationTarget('position', item.positionId)] : []),
    ],
  }), []);

  return useSelectorAppendQuery<LaborRoleRelatedItem, ListSelectorItem>({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.laborRoles.keys.list,
      'related',
      String(laborRoleId),
      kind,
      ...(temporalBucket ? [temporalBucket] : []),
    ],
    fetchPage: (page, size, query, signal) => listLaborRoleRelations(
      laborRoleId,
      kind,
      page,
      size,
      query,
      temporalBucket, signal
    ),
    mapToSelectorItem,
    pageSize: kind === 'identities' && temporalBucket ? 200 : 20,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.laborRoles.list.staleTime,
    gcTime: DOMAIN_QUERIES.laborRoles.list.gcTime,
    meta: governedOperationDependencyRefreshQueryMeta(...(kind === 'positions'
      ? ['PositionLaborRole'] as const
      : kind === 'unit-positions'
        ? ['OrganizationUnitPositionLaborRole'] as const
        : [
          'PositionLaborRole',
          'OrganizationUnitPositionLaborRole',
          'PersonAdditionalLaborRoleAssignment',
          'PersonOrganizationalAssignment',
        ] as const)),
  });
}
