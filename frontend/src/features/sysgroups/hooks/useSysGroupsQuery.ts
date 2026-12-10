import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useCallback, useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { listSysGroups, loadSysGroupRecords, type SysGroupStatusFilter } from '../api/sysGroupsRepository';
import type { SysGroup } from '../sysGroupTypes';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export function useSysGroupsQuery(initialPageSize = DEFAULT_PAGE_SIZE) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<SysGroupStatusFilter>('all');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const queryClient = useQueryClient();

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  const query = useQuery({
    ...DOMAIN_QUERIES.sysGroups.table,
    queryKey: [...DOMAIN_QUERIES.sysGroups.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) => listSysGroups(page, pageSize, debouncedSearch, statusFilter, sort, undefined, signal),
    placeholderData: previous => previous,
    meta: governedOperationPagedQueryMeta<SysGroup>('SysGroup', loadSysGroupRecords),
    refetchOnMount: current => governedOperationRefetchOnMount(
      current.state.data?.items.flatMap(visibleEntityOperations),
    ),
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.items.flatMap(visibleEntityOperations),
    ),
    refetchIntervalInBackground: false,
  });

  useEffect(() => {
    if (!query.data) return;
    setPage(current => Math.min(current, Math.max(1, Math.ceil(query.data.total / pageSize))));
  }, [pageSize, query.data]);

  const { refresh, refreshing } = useTableQueryRefresh({ queryKeys: [DOMAIN_QUERIES.sysGroups.keys.table] });
  const refreshSilently = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.domain });
  }, [queryClient]);
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);

  return {
    items: refreshing ? [] : query.data?.items ?? [],
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    statusFilter,
    sort,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    error: query.error,
    refresh,
    refreshSilently,
    changeSort,
    setSearch: (value: string) => { setSearchValue(value); setPage(1); },
    setStatusFilter: (value: SysGroupStatusFilter) => { setStatusFilterValue(value); setPage(1); },
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
  };
}

export type { SysGroupStatusFilter };
