import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { listAgileRoleConfigurations, loadAgileRoleConfigurationRecords } from '../api/agileRoleConfigurationsRepository';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import type { AgileStatusFilter } from '../../shared/domain/agileCommon.types';

export function useAgileRoleConfigurationsQuery(initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'agileRole', direction: 'asc' });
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
    queryKey: [...DOMAIN_QUERIES.agileRoleConfigurations.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) => listAgileRoleConfigurations({
      page,
      pageSize,
      search: debouncedSearch,
      sortBy: sort?.field ?? 'agileRole',
      sortDir: sort?.direction ?? 'asc',
      status: statusFilter === 'all' ? undefined : statusFilter,
    }, signal),
    staleTime: DOMAIN_QUERIES.agileRoleConfigurations.table.staleTime,
    gcTime: DOMAIN_QUERIES.agileRoleConfigurations.table.gcTime,
    placeholderData: previous => previous,
    meta: withAgilePopulationDependencies(
      'AgileStructureRoleConfiguration',
      governedOperationPagedQueryMeta<AgileRoleConfigurationSummary>(
        'AgileStructureRoleConfiguration',
        loadAgileRoleConfigurationRecords,
      ),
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
    queryKeys: [DOMAIN_QUERIES.agileRoleConfigurations.keys.table],
  });
  const reportContext = useMemo<Readonly<Record<'search' | 'status' | 'sortBy' | 'sortDir', string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    sortBy: sort?.field ?? 'agileRole',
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
    setSearch: (value: string) => { setSearchValue(value); setPage(1); },
    setStatusFilter: (value: AgileStatusFilter) => { setStatusFilterValue(value); setPage(1); },
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
  };
}
