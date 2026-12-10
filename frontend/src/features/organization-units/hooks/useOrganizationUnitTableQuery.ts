import { useCallback, useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { listOrganizationUnitTable } from '../api/organizationUnitsRepository';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import type { OrganizationUnitStatusFilter } from '../domain/organizationUnitTypes';

export function useOrganizationUnitTableQuery(initialPageSize = 10) {
  const [page, setPage] = useHistoryEntryViewState('organization-units-page', 1);
  const [pageSize, setPageSize] = useHistoryEntryViewState('organization-units-page-size', initialPageSize);
  const [sort, setSort] = useHistoryEntryViewState<ColumnSort | null>('organization-units-sort', { field: 'name', direction: 'asc' });
  const [search, setSearchValue] = useHistoryEntryViewState('organization-units-search', '');
  const [statusFilter, setStatusFilterValue] = useHistoryEntryViewState<OrganizationUnitStatusFilter>('organization-units-status', 'all');
  const [typeFilter, setTypeFilterValue] = useHistoryEntryViewState('organization-units-type', '');
  const [responsibleFilter, setResponsibleFilterValue] = useHistoryEntryViewState('organization-units-responsible', '');
  const parameters = { page, pageSize, search, status: statusFilter, organizationUnitTypeId: typeFilter,
    responsiblePersonId: responsibleFilter, sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc' };
  const query = useQuery({
    ...DOMAIN_QUERIES.organizationUnits.table,
    queryKey: [...DOMAIN_QUERIES.organizationUnits.keys.table, 'sql-table', parameters],
    queryFn: ({ signal }) => listOrganizationUnitTable(parameters, signal),
    meta: governedOperationPagedRefreshQueryMeta<OrganizationUnit, Awaited<ReturnType<typeof listOrganizationUnitTable>>>('OrganizationUnit'),
    refetchOnMount: true,
    refetchInterval: current => governedOperationFallbackInterval(current.state.data?.items.flatMap(x => x.pendingOperations ?? x.governedOperations)),
    refetchIntervalInBackground: false,
  });
  const { refresh, refreshing } = useTableQueryRefresh({ queryKeys: [DOMAIN_QUERIES.organizationUnits.keys.table] });
  const changeSort = useCallback((field: string) => { setSort(current => nextColumnSort(current, field)); setPage(1); }, [setSort,setPage]);
  const setSearch = useCallback((value: string) => { setSearchValue(value.trimStart()); setPage(1); }, [setSearchValue,setPage]);
  const setStatusFilter = useCallback((value: OrganizationUnitStatusFilter) => { setStatusFilterValue(value); setPage(1); }, [setStatusFilterValue,setPage]);
  const setTypeFilter = useCallback((value: string) => { setTypeFilterValue(value); setPage(1); }, [setTypeFilterValue,setPage]);
  const setResponsibleFilter = useCallback((value: string) => { setResponsibleFilterValue(value); setPage(1); }, [setResponsibleFilterValue,setPage]);
  const onPageChange = useCallback((next: number, size?: number) => {
    setPage(next); if (size !== undefined && size !== pageSize) { setPageSize(size); setPage(1); }
  }, [pageSize,setPage,setPageSize]);
  const personMap = useMemo(() => new Map((query.data?.persons ?? []).map(person => [person.id,person])), [query.data?.persons]);
  const reportContext = useMemo<Readonly<Record<string,string>>>(() => ({ search: search.trim(), status: statusFilter === 'all' ? '' : statusFilter,
    organizationUnitTypeId: typeFilter, responsiblePersonId: responsibleFilter,
    sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc', catalogScope: 'table' }),
  [search,statusFilter,typeFilter,responsibleFilter,sort?.field,sort?.direction]);
  return { items: query.data?.items ?? [], sort,changeSort,total: query.data?.total ?? 0,totalCount: query.data?.totalCount ?? 0,
    page: query.data?.page ?? page,pageSize,search,setSearch,statusFilter,setStatusFilter,typeFilter,setTypeFilter,
    responsibleFilter,setResponsibleFilter,onPageChange,personMap,reportContext,
    loading: tableQueryLoading(query,refreshing),refreshing,isFetching: query.isFetching,error: query.error,refresh };
}
