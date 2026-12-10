import { withAgilePopulationDependencies } from '@/features/agile-governance/shared/domain/agilePopulationQueryMeta';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import { useAssignmentValidityBoundary } from '@/features/persons/shared/useAssignmentValidityBoundary';
import { agileAssignmentBoundaries } from '@/features/agile-governance/assignments/domain/agileAssignmentDisplayStatus';
import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { PagedResult } from '@/services/api';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { getOrganizationAgileAssignments } from '../api/agilePersonAssignmentsRepository';
export function useOrganizationAgileAssignmentsQuery(organizationScope: OrganizationScope) {
  const [search, setSearch] = useState('');
  const term = useDebouncedValue(search, 300);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [sort, setSort] = useState<ColumnSort>({ field: 'person', direction: 'asc' });
  useEffect(() => setPage(1), [organizationScope.type, organizationScope.id, organizationScope.includeDescendants, term]);
  function changeSort(field: string) { setSort(current => nextColumnSort(current, field)); setPage(1); }
  const query = useQuery<PagedResult<PersonAgileRoleAssignmentItem>>({ ...DOMAIN_QUERIES.personAgileRoleAssignments.table,
    queryKey: [...DOMAIN_QUERIES.personAgileRoleAssignments.keys.organizationScopeTable, organizationScope.type, organizationScope.id, organizationScope.includeDescendants ?? true, term, page, pageSize, sort],
    queryFn: ({ signal }) => getOrganizationAgileAssignments({ organizationScope, search: term, page, pageSize, sort }, signal),
    meta: withAgilePopulationDependencies('PersonAgileRoleAssignment', governedOperationPagedRefreshQueryMeta<
      PersonAgileRoleAssignmentItem,
      PagedResult<PersonAgileRoleAssignmentItem>
    >('PersonAgileRoleAssignment')),
    refetchOnMount: true, refetchOnWindowFocus: false,
    refetchInterval: current => governedOperationFallbackInterval(current.state.data?.items.flatMap(item => item.governedOperations)),
  });
  const queryClient = useQueryClient();
  const assignments = query.data?.items ?? [];
  const refreshRelated = () => invalidateOrganizationCatalogs(queryClient, ['persons', 'agile', 'technicalRoles', 'technicalPermissions']);
  useGovernedTerminalTransition(assignments.flatMap(item => item.governedOperations), refreshRelated);
  useAssignmentValidityBoundary(assignments.flatMap(agileAssignmentBoundaries), () => { void refreshRelated(); });
  useEffect(() => { if (query.data && query.data.page !== page) setPage(query.data.page); }, [query.data, page]);
  return { items: query.data?.items ?? [], total: query.data?.total ?? 0, success: query.isSuccess, loading: tableQueryLoading(query), refreshing: query.isFetching,
    error: query.error, search, setSearch, page, pageSize, setPage, setPageSize, sort, changeSort, refresh: query.refetch };
}
