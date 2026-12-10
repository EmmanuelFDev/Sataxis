import type { OrganizationScope } from '@/shared/api/organizationScope';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { listPositions, loadPositionRecords } from '../api/positionsRepository';
import type { PositionListItem, PositionStatus } from '../domain/types/positionTypes';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export interface UsePositionsQueryOptions {
  initialPageSize?: number;
  organizationScope?: OrganizationScope;
}

export type PositionStatusFilter = 'all' | PositionStatus;

export function usePositionsQuery({
  initialPageSize = 10,
  organizationScope,
}: UsePositionsQueryOptions = {}) {
  const [page, setPage] = useState(1);
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<PositionStatusFilter>('all');
  const [laborRoleId, setLaborRoleIdValue] = useState('');
  const [organizationUnitId, setOrganizationUnitIdValue] = useState('');

  const query = useQuery({
    queryKey: [
      ...(organizationScope
        ? [...DOMAIN_QUERIES.positions.keys.organizationScopeTable, organizationScope.type, organizationScope.id, organizationScope.includeDescendants ?? true]
        : DOMAIN_QUERIES.positions.keys.table),
      { page, pageSize, search, statusFilter, laborRoleId, organizationUnitId, sort },
    ],
    queryFn: ({ signal }) =>
      listPositions({
        page,
        pageSize,
        sortBy: sort?.field ?? 'name',
        sortDir: sort?.direction ?? 'asc',
        search,
        status: statusFilter === 'all' ? undefined : statusFilter,
        laborRoleId: laborRoleId || undefined,
        organizationUnitId: organizationUnitId || undefined,
        organizationScope,
      }, undefined, undefined, undefined, signal),
    staleTime: DOMAIN_QUERIES.positions.table.staleTime,
    gcTime: DOMAIN_QUERIES.positions.table.gcTime,
    placeholderData: organizationScope ? undefined : (previous) => previous,
    meta: governedOperationPagedQueryMeta<PositionListItem>('Position', loadPositionRecords),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(position => position.pendingOperations ?? position.governedOperations ?? []),
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(position => position.pendingOperations ?? position.governedOperations ?? []),
    ),
    refetchIntervalInBackground: false,
  });

  useEffect(() => { setPage(1); }, [organizationScope?.type, organizationScope?.id, organizationScope?.includeDescendants]);

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, []);

  const setStatusFilter = useCallback((value: PositionStatusFilter) => {
    setStatusFilterValue(value);
    setPage(1);
  }, []);

  const setLaborRoleId = useCallback((value: string) => {
    setLaborRoleIdValue(value);
    setPage(1);
  }, []);

  const setOrganizationUnitId = useCallback((value: string) => {
    setOrganizationUnitIdValue(value);
    setPage(1);
  }, []);

  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined) {
      setPageSize(nextPageSize);
    }
  }, []);

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.positions.keys.table],
  });

  const items = refreshing
    ? []
    : (query.data?.items ?? []).filter((item) => !item.isDeleted);

  const reportContext = useMemo<Readonly<Record<string, string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    laborRoleId,
    organizationUnitId,
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
  }), [laborRoleId, organizationUnitId, search, sort?.direction, sort?.field, statusFilter]);

  return {
    items,
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    laborRoleId,
    setLaborRoleId,
    organizationUnitId,
    setOrganizationUnitId,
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
