import { useEffect, useMemo } from 'react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { type AnyRecord } from '../../../utils/display';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import {
  loadApplicationCatalog,
  loadBusinessApplicationRecords,
  type ApplicationCatalogStatusFilter,
} from '../api/businessApplicationRepository';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { governedOperationCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { ApplicationRecord } from '../domain/businessApplicationTypes';

export type ApplicationListReportContext = Readonly<Record<
  'search' | 'status' | 'businessProcessId' | 'sortBy' | 'sortDir',
  string
>>;

interface ApplicationCatalogOptions {
  setError: (message: string) => void;
  initialPageSize?: number;
}

type Catalog = Awaited<ReturnType<typeof loadApplicationCatalog>>;

const applicationCatalogGovernedMeta = governedOperationCollectionQueryMeta<
  Catalog,
  ApplicationRecord
>(
  'BusinessApplication',
  catalog => catalog.applications,
  (catalog, applications) => ({ ...catalog, applications: [...applications] }),
  'collection',
  loadBusinessApplicationRecords,
);

export function useApplicationCatalog({ setError, initialPageSize = 10 }: ApplicationCatalogOptions) {
  const client = useQueryClient();
  const [search, setSearch] = useHistoryEntryViewState('applications-search', '');
  const [statusFilter, setStatusFilter] = useHistoryEntryViewState<ApplicationCatalogStatusFilter>('applications-status', 'all');
  const [businessProcessId, setBusinessProcessId] = useHistoryEntryViewState('applications-process', '');
  const [page, setPage] = useHistoryEntryViewState('applications-page', 1);
  const [pageSize, setPageSize] = useHistoryEntryViewState('applications-page-size', initialPageSize);
  const [sort, setSort] = useHistoryEntryViewState<ColumnSort | null>('applications-sort', { field: 'name', direction: 'asc' });
  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.businessApplications.keys.table, { page, pageSize, search, statusFilter, businessProcessId, sort }],
    queryFn: ({ signal }) => loadApplicationCatalog({ page, pageSize, search, statusFilter, businessProcessId, sort }, signal),
    ...DOMAIN_QUERIES.businessApplications.table,
    placeholderData: keepPreviousData,
    meta: applicationCatalogGovernedMeta,
  });

  useEffect(() => {
    if (query.data) {
      if (!query.isPlaceholderData && query.data.page && query.data.page !== page) setPage(query.data.page);
    }
  }, [query.data, query.isPlaceholderData, page, setPage]);
  useEffect(() => {
    setError(query.error ? query.error instanceof Error ? query.error.message : 'No se pudo cargar el catálogo de aplicaciones.' : '');
  }, [query.error, setError]);

  async function loadList() {
    await Promise.all([
      client.invalidateQueries({
        queryKey: DOMAIN_QUERIES.businessApplications.keys.table,
        refetchType: 'active',
      }),
      client.invalidateQueries({
        queryKey: DOMAIN_QUERIES.businessApplications.keys.governedStates,
        refetchType: 'active',
      }),
    ]);
  }
  function replaceApplication(application: AnyRecord) {
    const id = String(application.id ?? '');
    client.setQueriesData<Catalog>({ queryKey: DOMAIN_QUERIES.businessApplications.keys.table }, current => current ? {
      ...current, applications: current.applications.map(item => String(item.id ?? '') === id ? { ...item, ...application } : item),
    } : current);
    void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.businessApplications.keys.table });
  }
  function changeSort(next: ColumnSort | null) {
    setSort(next);
    setPage(1);
  }
  const reportContext = useMemo<ApplicationListReportContext>(() => ({
    search: search.trim(),
    status: statusFilter === 'all' ? '' : statusFilter === 'active' ? 'Active' : statusFilter === 'inactive' ? 'Inactive' : statusFilter,
    businessProcessId: businessProcessId.trim(),
    sortBy: sort?.field ?? 'name',
    sortDir: (sort?.direction ?? 'asc') as 'asc' | 'desc',
  }), [businessProcessId, search, sort, statusFilter]);
  const applications = query.data?.applications ?? [];
  return {
    applications,
    search, setSearch, statusFilter, setStatusFilter, businessProcessId, setBusinessProcessId,
    page: query.isPlaceholderData ? page : query.data?.page ?? page, setPage, pageSize, setPageSize, total: query.data?.total ?? 0,
    loadingList: tableQueryLoading(query), refreshingList: query.isFetching,
    filteredApplications: applications, loadList, replaceApplication,
    sort, changeSort,
    reportContext,
  };
}
