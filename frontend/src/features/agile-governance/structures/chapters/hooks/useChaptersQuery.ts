import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useQuery } from '@tanstack/react-query';
import { useCallback, useEffect, useMemo, useState } from 'react';
import type { AgileStatusFilter } from '../../../shared/domain/agileCommon.types';
import { listChapters, loadChapterRecords } from '../api/chaptersRepository';
import type { ChapterSummary } from '../domain/chapter.types';

export function useChaptersQuery(initialPageSize = 10) {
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
  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);
  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.agileChapters.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) => listChapters({
      page,
      pageSize,
      search: debouncedSearch,
      sortBy: sort?.field ?? 'name',
      sortDir: sort?.direction ?? 'asc',
      status: statusFilter === 'all' ? undefined : statusFilter,
    }, signal),
    staleTime: DOMAIN_QUERIES.agileChapters.table.staleTime,
    gcTime: DOMAIN_QUERIES.agileChapters.table.gcTime,
    placeholderData: previous => previous,
    meta: withAgilePopulationDependencies(
      'Chapter',
      governedOperationPagedQueryMeta<ChapterSummary>('Chapter', loadChapterRecords),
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
    queryKeys: [DOMAIN_QUERIES.agileChapters.keys.table],
  });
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
    reportContext,
    setSearch: (value: string) => {
      setSearchValue(value);
      setPage(1);
    },
    setStatusFilter: (value: AgileStatusFilter) => {
      setStatusFilterValue(value);
      setPage(1);
    },
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
  };
}
