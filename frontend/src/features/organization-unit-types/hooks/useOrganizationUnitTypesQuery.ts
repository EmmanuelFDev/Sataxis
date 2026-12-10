import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useState, useEffect, useCallback, useMemo } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';
import type { EntityId } from '@/shared/entityId';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { loadOrganizationUnitTypeRecords } from '../api/organizationUnitTypesRepository';

export interface UseOrganizationUnitTypesQueryOptions {
  initialPageSize?: number;
}

export function useOrganizationUnitTypesQuery(
  options: UseOrganizationUnitTypesQueryOptions = { initialPageSize: 10 }
) {
  const [pageSize, setPageSize] = useState(options.initialPageSize ?? 10);
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [statusFilter, setStatusFilter] = useState<'all' | 'Active' | 'Inactive'>('all');
  const [search, setSearch] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const queryClient = useQueryClient();

  useEffect(() => {
    const handler = setTimeout(() => {
      setDebouncedSearch(search);
    }, 300);
    return () => clearTimeout(handler);
  }, [search]);

  const handleSetSearch = useCallback((newSearch: string) => {
    setSearch(newSearch);
    setPage(1);
  }, []);

  const handleSetStatusFilter = useCallback((filter: 'all' | 'Active' | 'Inactive') => {
    setStatusFilter(filter);
    setPage(1);
  }, []);

  const handlePageChange = useCallback((newPage: number, newPageSize?: number) => {
    setPage(newPage);
    if (newPageSize !== undefined && newPageSize !== pageSize) {
      setPageSize(newPageSize);
    }
  }, [pageSize]);

  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.organizationUnitTypes.keys.table, page, pageSize, debouncedSearch, statusFilter, sort],
    queryFn: ({ signal }) =>
      api.list<OrganizationUnitTypeItem>(
        'organizationunittypes',
        page,
        pageSize,
        debouncedSearch || undefined,
        { sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc', filters: { isDeleted: 'false', ...(statusFilter === 'all' ? {} : { status: statusFilter }) } }, signal
      ),
    staleTime: DOMAIN_QUERIES.organizationUnitTypes.table.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnitTypes.table.gcTime,
    placeholderData: (previous) => previous,
    meta: governedOperationPagedQueryMeta<OrganizationUnitTypeItem>('OrganizationUnitType', loadOrganizationUnitTypeRecords),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? item.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });


  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [
      DOMAIN_QUERIES.organizationUnitTypes.keys.table,
      ['org-units-lookups'],
    ],
  });

  const rawItems = refreshing ? [] : query.data?.items ?? [];
  const totalCount = refreshing ? 0 : query.data?.total ?? 0;

  const refreshSilently = useCallback(async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.organizationUnitTypes.keys.domain }),
      queryClient.invalidateQueries({ queryKey: ['org-units-lookups'] }),
    ]);
  }, [queryClient]);


  const addItem = useCallback(
    (_newItem: OrganizationUnitTypeItem) => {
      void refreshSilently();
    },
    [refreshSilently]
  );

  const removeItem = useCallback(
    (_id: EntityId) => {
      void refreshSilently();
    },
    [refreshSilently]
  );

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: debouncedSearch.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [debouncedSearch, sort?.direction, sort?.field, statusFilter]);

  return {
    sort,
    changeSort,
    items: rawItems,
    allItems: rawItems,
    total: totalCount,
    page,
    pageSize,
    setPage,
    onPageChange: handlePageChange,
    search,
    setSearch: handleSetSearch,
    statusFilter,
    setStatusFilter: handleSetStatusFilter,
    reportContext,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    isFetching: query.isFetching,
    refresh,
    refreshSilently,
    addItem,
    removeItem,
  };
}
