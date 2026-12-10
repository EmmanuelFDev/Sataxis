import { useCallback, useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta, governedOperationPartitionedCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { getAgileOverview } from '../api/agileOverviewRepository';
import { buildAgileOverviewTree } from '../domain/agileOverviewTree';
import type { AgileStatusFilter } from '../../shared/domain/agileCommon.types';
import { AGILE_STRUCTURE_KINDS, type AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileOverviewData, AgileOverviewNode } from '../domain/agileOverview.types';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';

export function useAgileOverview() {
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<AgileStatusFilter>('all');
  const [kindFilter, setKindFilter] = useState<AgileStructureKind | ''>('');
  const [sort, setSort] = useState<ColumnSort>({ field: 'kind', direction: 'asc' });
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [debouncedSearch, setDebouncedSearch] = useState('');
  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);
  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.agileStructures.keys.overview, debouncedSearch, statusFilter, kindFilter, sort, page, pageSize],
    queryFn: ({ signal }) => getAgileOverview(
      debouncedSearch,
      statusFilter === 'all' ? undefined : statusFilter,
      kindFilter || undefined,
      sort,
      page,
      pageSize,
      signal,
    ),
    staleTime: DOMAIN_QUERIES.agileStructures.table.staleTime,
    gcTime: DOMAIN_QUERIES.agileStructures.table.gcTime,
    meta: combineGovernedOperationQueryMeta(
      governedOperationDependencyRefreshQueryMeta('PersonAgileRoleAssignment', 'AgileStructureRoleConfiguration', 'AgileRole', 'Person'),
      governedOperationPartitionedCollectionQueryMeta<AgileOverviewData, AgileOverviewNode>(
      AGILE_STRUCTURE_KINDS,
      data => data.nodes,
      node => node.kind,
      (data, nodes) => ({ ...data, nodes: [...nodes] }),
      ),
    ),
    refetchOnMount: current => governedOperationRefetchOnMount(
      current.state.data?.nodes.flatMap(node => node.pendingOperations ?? node.governedOperations),
    ),
    refetchInterval: current => governedOperationFallbackInterval(
      current.state.data?.nodes.flatMap(node => node.pendingOperations ?? node.governedOperations),
    ),
    refetchIntervalInBackground: false,
  });
  const tree = useMemo(() => buildAgileOverviewTree(query.data?.nodes ?? []), [query.data?.nodes]);
  const changeSearch = useCallback((value: string) => {
    setSearch(value);
    setPage(1);
  }, []);
  const changeStatusFilter = useCallback((value: AgileStatusFilter) => {
    setStatusFilter(value);
    setPage(1);
  }, []);
  const changeKindFilter = useCallback((value: AgileStructureKind | '') => {
    setKindFilter(value);
    setPage(1);
  }, []);
  const changePage = useCallback((nextPage: number, nextPageSize: number) => {
    setPage(nextPageSize === pageSize ? nextPage : 1);
    setPageSize(nextPageSize);
  }, [pageSize]);
  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);
  const reportContext = useMemo<Readonly<Record<'search' | 'status' | 'kind' | 'sortBy' | 'sortDir', string>>>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter,
    kind: kindFilter,
    sortBy: sort?.field ?? 'kind',
    sortDir: sort?.direction ?? 'asc',
  }), [kindFilter, search, sort, statusFilter]);
  return {
    ...query,
    loading: tableQueryLoading(query),
    search,
    setSearch: changeSearch,
    statusFilter,
    setStatusFilter: changeStatusFilter,
    kindFilter,
    setKindFilter: changeKindFilter,
    sort,
    changeSort,
    tree,
    page: query.data?.page ?? page,
    pageSize: query.data?.pageSize ?? pageSize,
    total: query.data?.total ?? 0,
    setPage: changePage,
    reportContext,
  };
}
