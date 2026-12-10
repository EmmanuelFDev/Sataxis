import type { OrganizationScope } from '@/shared/api/organizationScope';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { listLaborRoles, loadLaborRoleRecords } from '../api/laborRolesRepository';
import type { LaborRoleListItem, LaborRoleStatusFilter } from '../domain/laborRoleTypes';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export interface UseLaborRolesQueryOptions {
  initialPageSize?: number;
  organizationScope?: OrganizationScope;
}

export function useLaborRolesQuery({
  initialPageSize = 10,
  organizationScope,
}: UseLaborRolesQueryOptions = {}) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<LaborRoleStatusFilter>('all');

  const query = useQuery({
    queryKey: [
      ...(organizationScope
        ? [...DOMAIN_QUERIES.laborRoles.keys.organizationScopeTable, organizationScope.type, organizationScope.id, organizationScope.includeDescendants ?? true]
        : DOMAIN_QUERIES.laborRoles.keys.table),
      { page, pageSize, search, statusFilter, sort },
    ],
    queryFn: ({ signal }) =>
      listLaborRoles({
        page,
        pageSize,
        sortBy: sort?.field ?? 'name',
        sortDir: sort?.direction ?? 'asc',
        search,
        status: statusFilter === 'all' ? undefined : statusFilter,
        organizationScope,
      }, undefined, undefined, undefined, signal),
    staleTime: DOMAIN_QUERIES.laborRoles.table.staleTime,
    gcTime: DOMAIN_QUERIES.laborRoles.table.gcTime,
    placeholderData: organizationScope ? undefined : (previous) => previous,
    meta: governedOperationPagedQueryMeta<LaborRoleListItem>('LaborRole', loadLaborRoleRecords),
    refetchOnMount: (currentQuery) => {
      const operations = currentQuery.state.data?.items
        .flatMap(item => item.pendingOperations ?? item.governedOperations ?? []);
      return governedOperationRefetchOnMount(operations);
    },
    refetchInterval: (currentQuery) => {
      const operations = currentQuery.state.data?.items
        .flatMap(item => item.pendingOperations ?? item.governedOperations ?? []);
      return governedOperationFallbackInterval(operations);
    },
    refetchIntervalInBackground: false,
  });

  useEffect(() => { setPage(1); }, [organizationScope?.type, organizationScope?.id, organizationScope?.includeDescendants]);

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, []);

  const setStatusFilter = useCallback((value: LaborRoleStatusFilter) => {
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
    queryKeys: [DOMAIN_QUERIES.laborRoles.keys.table],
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
    items,
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    onPageChange,
    sort,
    changeSort,
    reportContext,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    isFetching: query.isFetching,
    error: query.error,
    refresh,
  };
}
