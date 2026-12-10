import { useMemo } from 'react';
import { searchConnectorSelectorOptions } from '../api/connectorSelectorRepository';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { Connector } from '../connectorTypes';

export interface UseConnectorInfiniteQueryOptions {
  platformId?: string | null;
  search?: string;
  pageSize?: number;
  enabled?: boolean;
}

export function useConnectorInfiniteQuery({
  platformId,
  search = '',
  pageSize = 20,
  enabled = true,
}: UseConnectorInfiniteQueryOptions = {}) {
  const appendQuery = useSelectorAppendQuery<Connector, MultiSelectOption<string>>({
    queryKeyPrefix: [...DOMAIN_QUERIES.connectors.keys.list, platformId ?? 'all', 'infinite-select'],
    fetchPage: (page, size, query, signal) => searchConnectorSelectorOptions(page, size, query, platformId, signal),
    mapToSelectorItem: item => {
      const id = item.id;
      const name = item.name ?? '';
      const code = item.code;
      return {
        value: id,
        label: code ? `${name} (${code})` : name,
        description: code,
      };
    },
    pageSize,
    search,
    enabled,
    staleTime: DOMAIN_QUERIES.connectors.select.staleTime,
    gcTime: DOMAIN_QUERIES.connectors.select.gcTime,
  });

  const connectorMap = useMemo(() => {
    const map = new Map<string, Connector>();
    appendQuery.data.forEach(item => {
      const id = item.id;
      if (id) {
        map.set(id, item);
      }
    });
    return map;
  }, [appendQuery.data]);

  return {
    items: appendQuery.items,
    connectors: appendQuery.data,
    connectorMap,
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

export default useConnectorInfiniteQuery;
