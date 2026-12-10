import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { useCallback, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { listAccessGovernancePolicies, loadAccessGovernancePolicyRecords } from '../api/accessGovernancePoliciesRepository';
import type { AccessGovernancePolicy, AccessGovernancePolicyStatus } from '../domain/accessGovernancePolicyModel';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export function useAccessGovernancePoliciesQuery(initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<'all' | AccessGovernancePolicyStatus>('all');
  const [criticalityFilter, setCriticalityFilterValue] = useState<'all' | 'Any' | 'Low' | 'Medium' | 'High' | 'Critical'>('all');
  const [grantFilter, setGrantFilterValue] = useState<'all' | 'true' | 'false'>('all');
  const [revokeFilter, setRevokeFilterValue] = useState<'all' | 'true' | 'false'>('all');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const debouncedSearch = useDebouncedValue(search, 300);

  const query = useQuery({
    ...DOMAIN_QUERIES.accessGovernancePolicies.table,
    queryKey: [
      ...DOMAIN_QUERIES.accessGovernancePolicies.keys.table,
      { page, pageSize, search: debouncedSearch, statusFilter, criticalityFilter, grantFilter, revokeFilter, sort },
    ],
    queryFn: ({ signal }) => listAccessGovernancePolicies({
      page,
      pageSize,
      search: debouncedSearch,
      status: statusFilter,
      criticality: criticalityFilter,
      appliesToGrant: grantFilter,
      appliesToRevoke: revokeFilter,
      sort,
    }, signal),
    placeholderData: previous => previous,
    meta: { ...governedOperationPagedQueryMeta<AccessGovernancePolicy>('AccessGovernancePolicy', loadAccessGovernancePolicyRecords), ...queryErrorNotification(
      'No se pudieron cargar las políticas de gobierno',
      'access-governance-policies-table-error',
    ) },
  });

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.accessGovernancePolicies.keys.table],
  });

  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, []);

  const setStatusFilter = useCallback((value: 'all' | AccessGovernancePolicyStatus) => {
    setStatusFilterValue(value);
    setPage(1);
  }, []);

  const setCriticalityFilter = useCallback((value: 'all' | 'Any' | 'Low' | 'Medium' | 'High' | 'Critical') => {
    setCriticalityFilterValue(value);
    setPage(1);
  }, []);

  const setGrantFilter = useCallback((value: 'all' | 'true' | 'false') => {
    setGrantFilterValue(value);
    setPage(1);
  }, []);

  const setRevokeFilter = useCallback((value: 'all' | 'true' | 'false') => {
    setRevokeFilterValue(value);
    setPage(1);
  }, []);

  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined) setPageSize(nextPageSize);
  }, []);

  return {
    items: refreshing ? [] : query.data?.items ?? [],
    total: refreshing ? 0 : query.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    criticalityFilter,
    setCriticalityFilter,
    grantFilter,
    setGrantFilter,
    revokeFilter,
    setRevokeFilter,
    sort,
    changeSort,
    onPageChange,
    loading: tableQueryLoading(query, refreshing),
    refreshing,
    refresh,
  };
}
