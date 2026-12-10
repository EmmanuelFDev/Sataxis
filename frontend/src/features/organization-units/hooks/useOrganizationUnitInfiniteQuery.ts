import { useMemo } from 'react';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { OrganizationUnitOptionItem } from './useOrganizationUnitOptionsQuery';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

export interface UseOrganizationUnitInfiniteQueryOptions {
  search?: string;
  pageSize?: number;
  enabled?: boolean;
}

export function useOrganizationUnitInfiniteQuery({
  search = '',
  pageSize = 20,
  enabled = true,
}: UseOrganizationUnitInfiniteQueryOptions = {}) {
  const appendQuery = useSelectorAppendQuery<OrganizationUnitOptionItem, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.organizationUnits.keys.list, 'infinite-select'],
    fetchPage: async (page, size, query, signal) => {
      const res = await api.list<OrganizationUnitOptionItem>(
        'organizationunits',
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
    mapToSelectorItem: (unit) => ({
      value: String(unit.id),
      label: unit.name,
      description: unit.code,
    }),
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.organizationUnits.select.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnits.select.gcTime,
    meta: governedOperationPagedQueryMeta<
      OrganizationUnitOptionItem,
      SelectorPagedResult<OrganizationUnitOptionItem>
    >('OrganizationUnit'),
  });

  const rawMap = useMemo(() => {
    const map = new Map<string, OrganizationUnitOptionItem>();
    appendQuery.data.forEach((unit) => {
      map.set(String(unit.id), unit);
    });
    return map;
  }, [appendQuery.data]);

  return {
    items: appendQuery.items,
    rawUnits: appendQuery.data,
    unitMap: rawMap,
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

export default useOrganizationUnitInfiniteQuery;
