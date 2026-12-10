import { useMemo } from 'react';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { LaborRoleOptionItem } from './useLaborRoleOptionsQuery';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { SelectorPagedResult } from '@/shared/hooks/useSelectorAppendQuery';

export interface UseLaborRoleInfiniteQueryOptions {
  search?: string;
  pageSize?: number;
  enabled?: boolean;
}

export function useLaborRoleInfiniteQuery({
  search = '',
  pageSize = 20,
  enabled = true,
}: UseLaborRoleInfiniteQueryOptions = {}) {
  const appendQuery = useSelectorAppendQuery<LaborRoleOptionItem, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.laborRoles.keys.list, 'infinite-select'],
    fetchPage: async (page, size, query, signal) => {
      const res = await api.list<LaborRoleOptionItem>(
        'laborroles',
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
    mapToSelectorItem: role => {
      const id = String(role.id);
      const name = role.name;
      const code = role.code;
      return {
        value: id,
        label: name,
        description: code,
      };
    },
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.laborRoles.select.staleTime,
    gcTime: DOMAIN_QUERIES.laborRoles.select.gcTime,
    meta: governedOperationPagedQueryMeta<
      LaborRoleOptionItem,
      SelectorPagedResult<LaborRoleOptionItem>
    >('LaborRole'),
  });

  const laborRoleMap = useMemo(() => {
    const map = new Map<string, LaborRoleOptionItem>();
    appendQuery.data.forEach((role) => {
      const id = String(role.id);
      const name = role.name;
      const code = role.code;
      if (id) {
        map.set(id, { id, name, code });
      }
    });
    return map;
  }, [appendQuery.data]);

  return {
    items: appendQuery.items,
    laborRoles: appendQuery.data,
    laborRoleMap,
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

export default useLaborRoleInfiniteQuery;
