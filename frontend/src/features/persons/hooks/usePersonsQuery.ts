import { useCallback, useEffect, useMemo } from 'react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { getPerson, listPeople } from '../api/peopleRepository';
import type { PersonStatusFilter } from '../api/personContracts';
import type { Person } from '../domain/types/personTypes';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import { PERSON_GOVERNED_REALTIME_CHANGE_TYPES } from '../domain/personGovernedRealtime';

export interface UsePersonsQueryOptions {
  initialPageSize?: number;
  organizationScope?: OrganizationScope;
}

export type PersonListReportContext = Readonly<Record<
  'search' | 'employmentStatus' | 'primaryPositionId' | 'sortBy' | 'sortDir',
  string
>>;

export function usePersonsQuery({
  initialPageSize = 10,
  organizationScope,
}: UsePersonsQueryOptions = {}) {
  const scopeKey = organizationScope ? `${organizationScope.type}:${organizationScope.id}:${organizationScope.includeDescendants ?? true}` : 'catalog';
  const [pagination, setPagination] = useHistoryEntryViewState('persons:page', { scopeKey, page: 1 }, !organizationScope);
  const page = pagination.scopeKey === scopeKey ? pagination.page : 1;
  useEffect(() => {
    setPagination((current) => current.scopeKey === scopeKey
      ? current
      : { scopeKey, page: 1 });
  }, [scopeKey, setPagination]);
  const setPage = useCallback((nextPage: number) => {
    setPagination({ scopeKey, page: nextPage });
  }, [scopeKey, setPagination]);
  const [sort, setSort] = useHistoryEntryViewState<ColumnSort | null>('persons:sort',
    { field: 'visibleName', direction: 'asc' }, !organizationScope,
  );
  const changeSort = useCallback((field: string) => {
    setSort((current) => nextColumnSort(current, field));
    setPage(1);
  }, [setPage, setSort]);
  const [pageSize, setPageSize] = useHistoryEntryViewState('persons:pageSize', initialPageSize, !organizationScope);
  const [search, setSearchValue] = useHistoryEntryViewState('persons:search', '', !organizationScope);
  const [statusFilter, setStatusFilterValue] = useHistoryEntryViewState<PersonStatusFilter>('persons:status', 'all', !organizationScope);
  const [primaryPositionId, setPrimaryPositionIdValue] = useHistoryEntryViewState('persons:position', '', !organizationScope);
  const tableKey = useMemo(() => organizationScope
    ? [...DOMAIN_QUERIES.persons.keys.organizationScopeTable, organizationScope.type, String(organizationScope.id), organizationScope.includeDescendants ?? true]
    : DOMAIN_QUERIES.persons.keys.table,
  [organizationScope?.type, organizationScope?.id, organizationScope?.includeDescendants]);

  const query = useQuery({
    queryKey: [
      ...tableKey,
      { page, pageSize, search, statusFilter, primaryPositionId, sort },
    ],
    queryFn: ({ signal }) =>
      listPeople(page, pageSize, search, statusFilter, '', sort, primaryPositionId, organizationScope, signal),
    staleTime: DOMAIN_QUERIES.persons.table.staleTime,
    gcTime: DOMAIN_QUERIES.persons.table.gcTime,
    placeholderData: (previous, previousQuery) =>
      previousQuery?.queryKey.length === tableKey.length + 1
      && tableKey.every((part, index) => previousQuery.queryKey[index] === part)
        ? previous
        : undefined,
    meta: governedOperationPagedQueryMeta<Person>(
      'Person',
      ids => Promise.all(ids.map(item => getPerson(item))),
      PERSON_GOVERNED_REALTIME_CHANGE_TYPES,
    ),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap((person) => person.pendingOperations),
      currentQuery.state.isInvalidated,
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap((person) => person.pendingOperations),
    ),
    refetchIntervalInBackground: false,
  });

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, [setPage, setSearchValue]);

  const setStatusFilter = useCallback((value: PersonStatusFilter) => {
    setStatusFilterValue(value);
    setPage(1);
  }, [setPage, setStatusFilterValue]);

  const setPrimaryPositionId = useCallback((value: string) => {
    setPrimaryPositionIdValue(value);
    setPage(1);
  }, [setPage, setPrimaryPositionIdValue]);

  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined) {
      setPageSize(nextPageSize);
    }
  }, [setPage, setPageSize]);

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [tableKey],
  });

  const items: Person[] = useMemo(
    () =>
      refreshing
        ? []
        : (query.data?.items ?? []).filter((item) => !item.isDeleted),
    [query.data?.items, refreshing],
  );
  const reportContext = useMemo<PersonListReportContext>(() => ({
    search: search.trim(),
    employmentStatus: statusFilter.toLowerCase() === 'all' ? '' : statusFilter,
    primaryPositionId,
    sortBy: sort?.field ?? 'visibleName',
    sortDir: sort?.direction ?? 'asc',
  }), [primaryPositionId, search, sort, statusFilter]);

  return {
    items,
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    primaryPositionId,
    setPrimaryPositionId,
    onPageChange,
    sort,
    changeSort,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    isFetching: query.isFetching,
    error: query.error,
    refresh,
    reportContext,
  };
}
