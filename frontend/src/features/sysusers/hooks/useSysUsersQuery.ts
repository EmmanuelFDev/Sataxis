import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import type { EntityId } from '@/shared/entityId';
import { listSysRoles, listSysUsers, loadSysUserRecords } from '../api/sysUsersRepository';
import type { SysUser } from '../domain/sysUserTypes';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export type SysUserStatusFilter = 'all' | 'active' | 'inactive';

export function useSysUsersQuery(initialPageSize = DEFAULT_PAGE_SIZE) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [debouncedSearch, setDebouncedSearch] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<SysUserStatusFilter>('all');
  const [selectedRoleIds, setSelectedRoleIdsValue] = useState<EntityId[]>([]);
  const [roleSearch, setRoleSearchValue] = useState('');
  const [debouncedRoleSearch, setDebouncedRoleSearch] = useState('');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'title', direction: 'asc' });
  const queryClient = useQueryClient();
  const knownRoleOptionsRef = useRef(new Map<string, { value: string; label: string }>());

  const rolesQuery = useQuery({
    ...DOMAIN_QUERIES.sysRoles.select,
    queryKey: [...DOMAIN_QUERIES.sysRoles.keys.select, 'sysusers-filter', debouncedRoleSearch],
    queryFn: ({ signal }) => listSysRoles(debouncedRoleSearch, signal),
  });

  const roleOptions = useMemo(() => {
    const currentOptions = (rolesQuery.data?.items ?? []).map(role => ({
      value: String(role.id),
      label: role.name || role.code,
    }));
    currentOptions.forEach(option => knownRoleOptionsRef.current.set(option.value, option));
    const options = new Map(currentOptions.map(option => [option.value, option]));
    selectedRoleIds.forEach(id => {
      const known = knownRoleOptionsRef.current.get(String(id));
      if (known) options.set(known.value, known);
    });
    return Array.from(options.values());
  }, [rolesQuery.data, selectedRoleIds]);

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedSearch(search), 300);
    return () => window.clearTimeout(timer);
  }, [search]);

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedRoleSearch(roleSearch), 300);
    return () => window.clearTimeout(timer);
  }, [roleSearch]);

  const query = useQuery({
    queryKey: [
      ...DOMAIN_QUERIES.sysUsers.keys.table,
      page,
      pageSize,
      debouncedSearch,
      statusFilter,
      selectedRoleIds,
      sort,
    ],
    queryFn: ({ signal }) => listSysUsers(page, pageSize, debouncedSearch, statusFilter, sort, selectedRoleIds, signal),
    staleTime: DOMAIN_QUERIES.sysUsers.table.staleTime,
    gcTime: DOMAIN_QUERIES.sysUsers.table.gcTime,
    placeholderData: previous => previous,
    meta: governedOperationPagedQueryMeta<SysUser>('SysUser', loadSysUserRecords),
    refetchOnMount: currentQuery => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(visibleEntityOperations),
    ),
    refetchInterval: currentQuery => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(visibleEntityOperations),
    ),
    refetchIntervalInBackground: false,
  });

  useEffect(() => {
    if (!query.data) return;
    setPage(current => Math.min(current, Math.max(1, Math.ceil(query.data.total / pageSize))));
  }, [pageSize, query.data]);

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.sysUsers.keys.table],
  });

  const refreshSilently = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysUsers.keys.domain });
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
    selectedRoleIds,
    roleSearch,
    roleOptions,
    rolesLoading: rolesQuery.isLoading,
    sort,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    error: query.error,
    refresh,
    refreshSilently,
    changeSort,
    setSearch: (value: string) => { setSearchValue(value); setPage(1); },
    setStatusFilter: (value: SysUserStatusFilter) => { setStatusFilterValue(value); setPage(1); },
    setSelectedRoleIds: (values: string[]) => { setSelectedRoleIdsValue(values); setPage(1); },
    setRoleSearch: setRoleSearchValue,
    onPageChange: (nextPage: number, nextPageSize?: number) => {
      setPage(nextPage);
      if (nextPageSize !== undefined) setPageSize(nextPageSize);
    },
  };
}
