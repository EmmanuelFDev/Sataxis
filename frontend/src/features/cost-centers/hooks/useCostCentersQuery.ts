import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useCallback, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { listCostCenters, loadCostCenterRecords } from '../api/costCentersRepository';
import type { CostCenter } from '../domain/costCenterTypes';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export interface UseCostCentersQueryOptions {
  initialPageSize?: number;
}

export type CostCenterStatusFilter = 'all' | 'Active' | 'Inactive';

export function useCostCentersQuery({
  initialPageSize = 10,
}: UseCostCentersQueryOptions = {}) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<CostCenterStatusFilter>('all');

  const query = useQuery({
    queryKey: [
      ...DOMAIN_QUERIES.costCenters.keys.table,
      { page, pageSize, search, statusFilter, sort },
    ],
    queryFn: ({ signal }) => listCostCenters({
      page,
      pageSize,
      search,
      status: statusFilter,
      sortBy: sort?.field ?? 'name',
      sortDir: sort?.direction ?? 'asc',
    }, signal),
    staleTime: DOMAIN_QUERIES.costCenters.table.staleTime,
    gcTime: DOMAIN_QUERIES.costCenters.table.gcTime,
    placeholderData: (previous) => previous,
    meta: {
      ...queryErrorNotification('No se pudieron cargar los centros de costo'),
      ...governedOperationPagedQueryMeta<CostCenter>('CostCenter', loadCostCenterRecords),
    },
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, []);

  const setStatusFilter = useCallback((value: CostCenterStatusFilter) => {
    setStatusFilterValue(value);
    setPage(1);
  }, []);

  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined) {
      setPageSize(nextPageSize);
    }
  }, []);

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.costCenters.keys.table],
  });

  const items = refreshing
    ? []
    : (query.data?.items ?? []).filter((item) => !item.isDeleted);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [search, sort?.direction, sort?.field, statusFilter]);

  return {
    sort,
    changeSort,
    items,
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    onPageChange,
    reportContext,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    isFetching: query.isFetching,
    error: query.error,
    refresh,
  };
}
