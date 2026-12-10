import { useMemo } from 'react';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { searchByOrganizationUnitId } from '@/features/organization-unit-positions/api/organizationUnitPositionsRepository';
import type { PositionOptionItem } from './usePositionOptionsQuery';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

export interface UsePositionInfiniteQueryOptions {
  organizationUnitId?: EntityId | string | null;
  search?: string;
  pageSize?: number;
  enabled?: boolean;
}

export function usePositionInfiniteQuery({
  organizationUnitId,
  search = '',
  pageSize = 20,
  enabled = true,
}: UsePositionInfiniteQueryOptions = {}) {
  const isFilteredByUnit = Boolean(organizationUnitId);
  const cleanUnitId = organizationUnitId !== null && organizationUnitId !== undefined && organizationUnitId !== ''
    ? String(organizationUnitId)
    : '';

  const appendQuery = useSelectorAppendQuery<PositionOptionItem, MultiSelectOption<string>>({
    queryKeyPrefix: isFilteredByUnit
      ? [...DOMAIN_QUERIES.organizationUnitPositions.keys.select, 'infinite', cleanUnitId]
      : [...DOMAIN_QUERIES.positions.keys.list, 'infinite-select'],
    fetchPage: async (page, size, query, signal) => {
      if (isFilteredByUnit) {
        const { items, totalCount } = await searchByOrganizationUnitId(cleanUnitId, page, size, query, signal);
        const mappedItems: PositionOptionItem[] = items.map((item) => {
          return {
            id: String(item.positionId),
            organizationUnitPositionId: String(item.id),
            name: item.position?.name ?? `Puesto ${item.positionId}`,
            code: item.position?.code,
          };
        });

        return {
          items: mappedItems,
          total: totalCount,
          page,
          pageSize: size,
        };
      }

      const res = await api.list<PositionOptionItem>(
        'positions',
        page,
        size,
        query || undefined,
        { sortBy: 'name', sortDir: 'asc' }, signal
      );
      return {
        items: res.items ?? [],
        total: res.total ?? 0,
        page: res.page,
        pageSize: res.pageSize,
      };
    },
    mapToSelectorItem: (pos) => ({
      value: String(pos.id),
      label: pos.name,
      description: pos.code,
    }),
    pageSize,
    search,
    enabled: enabled && (!isFilteredByUnit || Boolean(cleanUnitId)),
    staleTime: DOMAIN_QUERIES.positions.select.staleTime,
    gcTime: DOMAIN_QUERIES.positions.select.gcTime,
    meta: governedOperationPagedQueryMeta<
      PositionOptionItem,
      SelectorPagedResult<PositionOptionItem>
    >('Position'),
  });

  const positionMap = useMemo(() => {
    const map = new Map<string, PositionOptionItem>();
    appendQuery.data.forEach((pos) => {
      map.set(String(pos.id), pos);
    });
    return map;
  }, [appendQuery.data]);

  return {
    items: appendQuery.items,
    positions: appendQuery.data,
    positionMap,
    total: appendQuery.total,
    isLoading: appendQuery.isLoading,
    isError: appendQuery.isError,
    error: appendQuery.error,
    isFetchingNextPage: appendQuery.isFetchingNextPage,
    hasNextPage: appendQuery.hasNextPage,
    fetchNextPage: appendQuery.fetchNextPage,
    refetch: appendQuery.refetch,
  };
}

export default usePositionInfiniteQuery;
