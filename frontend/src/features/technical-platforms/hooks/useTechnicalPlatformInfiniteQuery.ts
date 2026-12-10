import { useMemo } from 'react';
import { api, type PagedResult } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';

export interface UseTechnicalPlatformInfiniteQueryOptions {
  search?: string;
  pageSize?: number;
  enabled?: boolean;
}

export function useTechnicalPlatformInfiniteQuery({
  search = '',
  pageSize = 20,
  enabled = true,
}: UseTechnicalPlatformInfiniteQueryOptions = {}) {
  const appendQuery = useSelectorAppendQuery<TechnicalPlatform, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.technicalPlatforms.keys.list, 'infinite-select'],
    fetchPage: async (page, size, query, signal) => {
      const res = await api.raw<PagedResult<TechnicalPlatform>>(
        `/api/technicalplatforms?search=${encodeURIComponent(query || '')}&page=${page}&pageSize=${size}`, { signal: signal }
      );
      return {
        items: res?.items ?? [],
        total: res?.total ?? 0,
        page: res?.page ?? page,
        pageSize: res?.pageSize ?? size,
      };
    },
    mapToSelectorItem: (item: any) => {
      const id = String(item.id ?? item.Id ?? '');
      const name = String(item.name ?? item.Name ?? '');
      const code = item.code ?? item.Code ?? undefined;
      return {
        value: id,
        label: code ? `${name} (${code})` : name,
        description: code,
      };
    },
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.technicalPlatforms.select.staleTime,
    gcTime: DOMAIN_QUERIES.technicalPlatforms.select.gcTime,
  });

  const platformMap = useMemo(() => {
    const map = new Map<string, TechnicalPlatform>();
    appendQuery.data.forEach((item: any) => {
      const id = String(item.id ?? item.Id ?? '');
      if (id) {
        map.set(id, item);
      }
    });
    return map;
  }, [appendQuery.data]);

  return {
    items: appendQuery.items,
    platforms: appendQuery.data,
    platformMap,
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

export default useTechnicalPlatformInfiniteQuery;
