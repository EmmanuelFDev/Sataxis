import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import type { EntityId } from '@/shared/entityId';
import { listBusinessProcesses, loadBusinessProcessRecords } from '../api/businessProcessesRepository';
import type { BusinessProcessItem, BusinessProcessStatus } from '../types/businessProcess.types';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { governedQueryReadiness } from '@/shared/governed-operations/governedEntityState';

export function useBusinessProcessesQuery(initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<'all' | BusinessProcessStatus>('all');
  const queryClient = useQueryClient();

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  const query = useQuery({
    queryKey: [
      ...DOMAIN_QUERIES.businessProcesses.keys.table,
      page,
      pageSize,
      debouncedSearch,
      statusFilter,
      sort,
    ],
    queryFn: ({ signal }) => listBusinessProcesses(page, pageSize, debouncedSearch, statusFilter, sort, signal),
    staleTime: DOMAIN_QUERIES.businessProcesses.table.staleTime,
    gcTime: DOMAIN_QUERIES.businessProcesses.table.gcTime,
    placeholderData: previous => previous,
    meta: governedOperationPagedQueryMeta<BusinessProcessItem>('BusinessProcess', loadBusinessProcessRecords),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.businessProcesses.keys.table],
  });

  const refreshSilently = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.businessProcesses.keys.domain });
  }, [queryClient]);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: debouncedSearch.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [debouncedSearch, sort?.direction, sort?.field, statusFilter]);

  return {
    sort,
    changeSort,
    items: refreshing ? [] : query.data?.items ?? [],
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    statusFilter,
    reportContext,
    loading: tableQueryLoading(query, refreshing),
    governanceReadiness: governedQueryReadiness(query),
    refreshing,
    refresh,
    refreshSilently,
    setSearch: (value: string) => { setSearchValue(value); setPage(1); },
    setStatusFilter: (value: 'all' | BusinessProcessStatus) => { setStatusFilterValue(value); setPage(1); },
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
    addItem: (_item: BusinessProcessItem) => { void refreshSilently(); },
    removeItem: (_id: EntityId) => { void refreshSilently(); },
  };
}
