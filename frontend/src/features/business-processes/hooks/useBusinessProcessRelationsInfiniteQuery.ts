import { useCallback } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  listBusinessProcessRelations,
  type BusinessProcessRelatedItem,
  type BusinessProcessRelationKind,
} from '../api/businessProcessRelationsRepository';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';

export function useBusinessProcessRelationsInfiniteQuery(
  businessProcessId: EntityId,
  kind: BusinessProcessRelationKind,
  search: string,
  validityBucket?: TemporalRelationBucket,
) {
  const mapToSelectorItem = useCallback((item: BusinessProcessRelatedItem): ListSelectorItem => ({
    id: String(item.id),
    name: item.name,
    secondaryText: item.secondaryText,
    category: item.kind === 'application' ? 'Aplicación' : 'Tribe',
    badge: item.status || undefined,
    badgeVariant: item.status.toLowerCase() === 'active' || item.status.toLowerCase() === 'activo'
      ? 'green'
      : 'gray',
    navigationTargets: [entityNavigationTarget(item.kind === 'application' ? 'application' : 'tribe', item.id)],
  }), []);

  return useSelectorAppendQuery<BusinessProcessRelatedItem, ListSelectorItem>({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.businessProcesses.keys.list,
      'related',
      String(businessProcessId),
      kind,
      validityBucket ?? 'all',
    ],
    fetchPage: (page, size, query, signal) => listBusinessProcessRelations(
      businessProcessId,
      kind,
      page,
      size,
      query,
      validityBucket, signal
    ),
    mapToSelectorItem,
    pageSize: 20,
    search,
    staleTime: DOMAIN_QUERIES.businessProcesses.list.staleTime,
    gcTime: DOMAIN_QUERIES.businessProcesses.list.gcTime,
    meta: governedOperationPagedRefreshQueryMeta<
      BusinessProcessRelatedItem,
      SelectorPagedResult<BusinessProcessRelatedItem>
    >(kind === 'applications' ? 'BusinessApplication' : 'Tribe'),
  });
}
