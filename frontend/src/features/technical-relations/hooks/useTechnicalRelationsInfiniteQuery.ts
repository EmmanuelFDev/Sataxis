import { createElement, useCallback } from 'react';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import type { TemporalRelationBucket } from '@/shared/domain/temporalRelationBucket';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import {
  listTechnicalRelations,
  type TechnicalRelationItem,
  type TechnicalRelationKind,
} from '../api/technicalRelationsRepository';
import type { EntityId } from '@/shared/entityId';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';

export function useTechnicalRelationsInfiniteQuery(
  parentId: EntityId,
  kind: TechnicalRelationKind,
  search: string,
  enabled = true,
  temporalBucket?: TemporalRelationBucket,
) {
  const mapToSelectorItem = useCallback((item: TechnicalRelationItem): ListSelectorItem => ({
    id: item.id,
    name: item.name,
    secondaryText: item.secondaryText,
    category: item.category,
    statusIndicator: item.badge
      ? createElement(StatusIndicatorPill, { value: item.badge, minimal: false, hideWhenActive: true })
      : undefined,
    navigationTargets: item.navigationTarget
      ? [entityNavigationTarget(item.navigationTarget.kind, item.navigationTarget.id)]
      : undefined,
  }), []);

  return useSelectorAppendQuery<TechnicalRelationItem, ListSelectorItem>({
    queryKeyPrefix: [
      'technical-relations',
      kind,
      String(parentId),
      ...(temporalBucket ? [temporalBucket] : []),
    ],
    fetchPage: (page, pageSize, term, signal) => listTechnicalRelations(parentId, kind, page, pageSize, term, temporalBucket, signal),
    mapToSelectorItem,
    pageSize: 20,
    search,
    enabled: enabled && Boolean(parentId),
    staleTime: 60_000,
    gcTime: 300_000,
  });
}
