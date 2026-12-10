import { useCallback } from 'react';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { getTechnicalAccessTable } from '@/features/catalog/technicalAccessTableRepository';
import type { TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

export type ApplicationTechnicalAccessKind = 'technicalroles' | 'technicalpermissions';

const identity = (item: TechnicalAccessTableItem) => item;

export function useApplicationTechnicalAccessInfiniteQuery({
  kind,
  businessApplicationId,
  search,
  enabled = true,
}: {
  kind: ApplicationTechnicalAccessKind;
  businessApplicationId?: EntityId;
  search: string;
  enabled?: boolean;
}) {
  const debouncedSearch = useDebouncedValue(search, 300);
  const domain = kind === 'technicalroles' ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions;
  const fetchPage = useCallback((page: number, pageSize: number, requestSearch: string) =>
    getTechnicalAccessTable({
      kind: kind === 'technicalroles' ? 'technicalRole' : 'technicalPermission',
      businessApplicationId,
      page,
      pageSize,
      search: requestSearch,
      status: 'All',
      sort: { field: 'name', direction: 'asc' },
    }), [businessApplicationId, kind]);

  const query = useSelectorAppendQuery<TechnicalAccessTableItem, TechnicalAccessTableItem>({
    queryKeyPrefix: [...domain.keys.list, 'application', businessApplicationId ?? '', kind],
    fetchPage,
    mapToSelectorItem: identity,
    pageSize: 20,
    search: debouncedSearch,
    enabled: enabled && Boolean(businessApplicationId),
    live: {
      meta: governedOperationPagedQueryMeta<
        TechnicalAccessTableItem,
        SelectorPagedResult<TechnicalAccessTableItem>
      >(kind === 'technicalroles' ? 'TechnicalRole' : 'TechnicalPermission'),
      refetchInterval: page => governedOperationFallbackInterval(page?.items.flatMap(visibleEntityOperations)) },
  });

  return { ...query, debouncedSearch };
}
