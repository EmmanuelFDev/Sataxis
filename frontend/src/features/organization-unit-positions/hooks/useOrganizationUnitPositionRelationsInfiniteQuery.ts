import { createElement, useCallback } from 'react';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { useRelatedListPendingStates } from '@/shared/governed-operations/useRelatedListPendingStates';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  listOrganizationUnitPositionRelations,
  type OrganizationUnitPositionRelationScope,
} from '../api/organizationUnitPositionsRepository';
import type { OrganizationUnitPositionRelation } from '../api/organizationUnitPositionSchemas';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

function roleNames(
  roles: Array<{ laborRole: { name: string } | null }>,
): string[] {
  return Array.from(new Set(
    roles.flatMap((role) => role.laborRole?.name ? [role.laborRole.name] : []),
  ));
}

export function useOrganizationUnitPositionRelationsInfiniteQuery(
  scope: OrganizationUnitPositionRelationScope,
  search: string,
  pageSize: number = 20,
  enabled: boolean = true,
) {
  const mapToSelectorItem = useCallback((relation: OrganizationUnitPositionRelation): ListSelectorItem => {
    const generalRoles = roleNames(relation.position?.positionLaborRoles ?? []);
    const contextualRoles = roleNames(relation.laborRoleAssignments);

    if (scope.kind === 'organizationUnit') {
      const roleDetails = [
        generalRoles.length ? `Generales: ${generalRoles.join(', ')}` : 'Sin roles generales',
        contextualRoles.length ? `Específicos: ${contextualRoles.join(', ')}` : 'Sin roles específicos',
      ];
      return {
        id: String(relation.id),
        name: relation.position?.name ?? 'Posición sin nombre',
        secondaryText: [relation.position?.code, ...roleDetails].filter(Boolean).join(' · '),
        category: 'Posición laboral',
        badge: `${new Set([...generalRoles, ...contextualRoles]).size} rol(es)`,
        badgeVariant: 'gray',
        navigationTargets: [entityNavigationTarget('position', relation.positionId)],
      };
    }

    return {
      id: String(relation.id),
      name: relation.organizationUnit?.name ?? 'Unidad sin nombre',
      secondaryText: [
        relation.organizationUnit?.code,
        contextualRoles.length
          ? `Roles laborales específicos: ${contextualRoles.join(', ')}`
          : 'Sin roles laborales específicos',
      ].filter(Boolean).join(' · '),
      category: 'Unidad organizativa',
      badge: contextualRoles.length ? `${contextualRoles.length} específico(s)` : undefined,
      badgeVariant: contextualRoles.length ? 'blue' : undefined,
      navigationTargets: [entityNavigationTarget('organizationUnit', relation.organizationUnitId)],
    };
  }, [scope.kind]);

  const relationsQuery = useSelectorAppendQuery<OrganizationUnitPositionRelation, ListSelectorItem>({
    meta: governedOperationPagedRefreshQueryMeta<
      OrganizationUnitPositionRelation,
      SelectorPagedResult<OrganizationUnitPositionRelation>
    >(
      'OrganizationUnitPosition',
      'OrganizationUnitPositionLaborRole',
      'PositionLaborRole',
    ),
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.organizationUnitPositions.keys.list,
      'related',
      scope.kind,
      String(scope.id),
    ],
    fetchPage: (page, size, query, signal) => listOrganizationUnitPositionRelations(
      scope,
      page,
      size,
      query, signal
    ),
    mapToSelectorItem,
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnitPositions.list.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnitPositions.list.gcTime,
  });
  const pending = useRelatedListPendingStates('OrganizationUnitPosition', relationsQuery.data.map(relation => relation.id), enabled);
  return { ...relationsQuery,
    items: relationsQuery.items.map(item => {
      const operations = pending.byId.get(item.id);
      const status = operations?.length ? createElement(GovernedOperationStatusCell, { operations, readOnly: true }) : undefined;
      return { ...item, statusIndicator: status, compactStatusIndicator: status };
    }),
    isError: relationsQuery.isError || pending.query.isError,
    error: relationsQuery.error ?? pending.query.error,
  };
}
