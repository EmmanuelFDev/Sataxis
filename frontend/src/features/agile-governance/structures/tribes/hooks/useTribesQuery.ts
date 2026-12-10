import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import type { AgileStatusFilter } from '../../../shared/domain/agileCommon.types';
import { listTribes, loadTribeRecords } from '../api/tribesRepository';
import type { TribeSummary } from '../domain/tribe.types';

export function useTribesQuery(initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<AgileStatusFilter>('all');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const queryClient = useQueryClient();

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.agileTribes.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) => listTribes({
      page,
      pageSize,
      search: debouncedSearch,
      sortBy: sort?.field ?? 'name',
      sortDir: sort?.direction ?? 'asc',
      status: statusFilter === 'all' ? undefined : statusFilter,
    }, signal),
    staleTime: DOMAIN_QUERIES.agileTribes.table.staleTime,
    gcTime: DOMAIN_QUERIES.agileTribes.table.gcTime,
    placeholderData: previous => previous,
    meta: withAgilePopulationDependencies(
      'Tribe',
      governedOperationPagedQueryMeta<TribeSummary>('Tribe', loadTribeRecords),
    ),
    refetchOnMount: current => governedOperationRefetchOnMount(
      current.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.agileTribes.keys.table],
  });
  const invalidate = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileTribes.keys.domain });
  }, [queryClient]);

  const reportContext = useMemo<Readonly<Record<'search' | 'status' | 'sortBy' | 'sortDir', string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [search, sort, statusFilter]);

  return {
    items: refreshing ? [] : query.data?.items ?? [],
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    statusFilter,
    sort,
    changeSort,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    refresh,
    invalidate,
    reportContext,
    setSearch: (value: string) => { setSearchValue(value); setPage(1); },
    setStatusFilter: (value: AgileStatusFilter) => { setStatusFilterValue(value); setPage(1); },
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
  };
}
