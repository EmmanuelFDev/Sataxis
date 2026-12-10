import {
  governedOperationCollectionQueryMeta,
  governedOperationPagedQueryMeta,
} from '@/shared/governed-operations/governedOperationQuery';
import { useCallback, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import {
  getAccessApprovalPolicy,
  listActionGovernancePolicies,
  loadActionGovernancePolicyRecords,
} from '../api/accessApprovalPolicyRepository';
import { mapAccessApprovalPolicy } from '../domain/accessApprovalPolicyMapper';
import type {
  AccessApprovalPolicy,
  ActionGovernancePolicy,
  GovernancePolicyStatus,
} from '../domain/accessApprovalPolicyTypes';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export function useAccessApprovalPoliciesQuery(initialPageSize = 10) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialPageSize);
  const [search, setSearchValue] = useState('');
  const [statusFilter, setStatusFilterValue] = useState<'all' | GovernancePolicyStatus>('all');
  const [entityFilter, setEntityFilterValue] = useState('all');
  const [operationFilter, setOperationFilterValue] = useState('all');
  const [sort, setSort] = useState<ColumnSort | null>({ field: 'name', direction: 'asc' });
  const debouncedSearch = useDebouncedValue(search, 300);

  const tableQuery = useQuery({
    queryKey: [
      ...DOMAIN_QUERIES.actionGovernancePolicies.keys.table,
      page,
      pageSize,
      debouncedSearch,
      statusFilter,
      entityFilter,
      operationFilter,
      sort,
    ],
    queryFn: ({ signal }) => listActionGovernancePolicies({
      page,
      pageSize,
      search: debouncedSearch,
      status: statusFilter,
      entity: entityFilter,
      operation: operationFilter,
      sort,
    }, signal),
    staleTime: DOMAIN_QUERIES.actionGovernancePolicies.table.staleTime,
    gcTime: DOMAIN_QUERIES.actionGovernancePolicies.table.gcTime,
    placeholderData: previous => previous,
    meta: { ...governedOperationPagedQueryMeta<ActionGovernancePolicy>('ActionGovernancePolicy', loadActionGovernancePolicyRecords), ...queryErrorNotification(
      'No se pudieron cargar las políticas de aprobación',
      'access-approval-policies-table-error',
    ) },
  });

  const catalogQuery = useQuery({
    queryKey: DOMAIN_QUERIES.actionGovernancePolicies.keys.list,
    queryFn: async ({ signal }) => mapAccessApprovalPolicy(await getAccessApprovalPolicy(signal)),
    staleTime: DOMAIN_QUERIES.actionGovernancePolicies.list.staleTime,
    gcTime: DOMAIN_QUERIES.actionGovernancePolicies.list.gcTime,
    meta: {
      ...governedOperationCollectionQueryMeta<AccessApprovalPolicy, ActionGovernancePolicy>(
        'ActionGovernancePolicy',
        data => data.policies,
        (data, policies) => ({ ...data, policies: [...policies] }),
      ),
      ...queryErrorNotification(
      'No se pudo cargar la configuración de políticas de aprobación',
      'access-approval-policies-catalog-error',
      ),
    },
  });

  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [
      DOMAIN_QUERIES.actionGovernancePolicies.keys.table,
      DOMAIN_QUERIES.actionGovernancePolicies.keys.list,
    ],
  });

  const changeSort = useCallback((field: string) => {
    setSort(current => nextColumnSort(current, field));
    setPage(1);
  }, []);

  const setSearch = useCallback((value: string) => {
    setSearchValue(value.trimStart());
    setPage(1);
  }, []);

  const setStatusFilter = useCallback((value: 'all' | GovernancePolicyStatus) => {
    setStatusFilterValue(value);
    setPage(1);
  }, []);

  const setOperationFilter = useCallback((value: string) => {
    setOperationFilterValue(value);
    setPage(1);
  }, []);

  const setEntityFilter = useCallback((value: string) => {
    setEntityFilterValue(value);
    setPage(1);
  }, []);

  const onPageChange = useCallback((nextPage: number, nextPageSize?: number) => {
    setPage(nextPage);
    if (nextPageSize !== undefined) setPageSize(nextPageSize);
  }, []);

  return {
    actionPolicies: catalogQuery.data?.actionPolicies ?? [],
    generalOperationReasonMode: !catalogQuery.isFetching && !catalogQuery.isError
      ? catalogQuery.data?.generalOperationReasonMode : undefined,
    items: refreshing ? [] : tableQuery.data?.items ?? [],
    total: refreshing ? 0 : tableQuery.data?.total ?? 0,
    page,
    pageSize,
    search,
    setSearch,
    statusFilter,
    setStatusFilter,
    entityFilter,
    setEntityFilter,
    operationFilter,
    setOperationFilter,
    sort,
    changeSort,
    onPageChange,
    loading: tableQueryLoading(tableQuery, refreshing) || catalogQuery.isLoading,
    refreshing,
    refresh,
  };
}
