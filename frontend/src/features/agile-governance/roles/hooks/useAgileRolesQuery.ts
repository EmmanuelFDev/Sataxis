import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { listAgileRoles, loadAgileRoleRecords } from '../api/agileRolesRepository';
import type { AgileRoleSummary } from '../domain/agileRole.types';
import type { AgileStatusFilter } from '../../shared/domain/agileCommon.types';

export function useAgileRolesQuery(initialPageSize = 10) {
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
    queryKey: [...DOMAIN_QUERIES.agileRoles.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) => listAgileRoles({
      page,
      pageSize,
      search: debouncedSearch,
      sortBy: sort?.field ?? 'name',
      sortDir: sort?.direction ?? 'asc',
      status: statusFilter === 'all' ? undefined : statusFilter,
    }, signal),
    staleTime: DOMAIN_QUERIES.agileRoles.table.staleTime,
    gcTime: DOMAIN_QUERIES.agileRoles.table.gcTime,
    placeholderData: previous => previous,
    meta: withAgilePopulationDependencies(
      'AgileRole',
      governedOperationPagedQueryMeta<AgileRoleSummary>('AgileRole', loadAgileRoleRecords),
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
    queryKeys: [DOMAIN_QUERIES.agileRoles.keys.table],
  });
  const invalidate = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.domain });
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
