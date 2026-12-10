import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { loadReferencePages } from '@/services/loadReferencePages';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { applyGovernedEntityStates } from '@/shared/governed-operations/governedEntityState';
import { listSoDRules } from '../api/sodRulesRepository';
import type { SoDRuleSortColumn, SoDRuleStatusFilter } from '../domain/sodRuleModel';
import { useSoDRuleGovernedStatesQuery } from './useSoDRuleGovernedStatesQuery';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export interface UseSoDRulesTableQueryOptions {
  initialPage?: number;
  initialPageSize?: number;
  initialStatusFilter?: SoDRuleStatusFilter;
  initialSortBy?: SoDRuleSortColumn;
  initialSortDir?: 'asc' | 'desc';
}

export function useSoDRulesTableQuery(options: UseSoDRulesTableQueryOptions = {}) {
  const [page, setPage] = useState(options.initialPage ?? 1);
  const [pageSize, setPageSize] = useState(options.initialPageSize ?? DEFAULT_PAGE_SIZE);
  const [searchValue, setSearchValue] = useState('');
  const [submittedSearch, setSubmittedSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<SoDRuleStatusFilter>(options.initialStatusFilter ?? 'All');
  const [sortBy, setSortBy] = useState<SoDRuleSortColumn>(options.initialSortBy ?? 'name');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>(options.initialSortDir ?? 'asc');
  const governedStatesQuery = useSoDRuleGovernedStatesQuery();

  const query = useQuery({
    ...DOMAIN_QUERIES.sodRules.table,
    queryKey: [
      ...DOMAIN_QUERIES.sodRules.keys.table,
      page,
      pageSize,
      submittedSearch,
      sortBy,
      sortDir,
      statusFilter,
    ],
    // Recuperar sólo las filas alcanzadas, con las mismas referencias de la tabla.
    meta: governedOperationPagedQueryMeta('SoDRule', ids => loadReferencePages(
      (page, pageSize) => listSoDRules({ ids, page, pageSize, sortBy: 'name', sortDir: 'asc', status: 'All' }),
    )),
    queryFn: ({ signal }) =>
      listSoDRules({
        page,
        pageSize,
        search: submittedSearch || undefined,
        sortBy,
        sortDir,
        status: statusFilter,
      }, signal),
  });
  const items = useMemo(
    () => applyGovernedEntityStates(query.data?.items ?? [], governedStatesQuery.data),
    [governedStatesQuery.data, query.data?.items],
  );

  const handleSearch = (value: string) => {
    setSearchValue(value);
    setSubmittedSearch(value.trim());
    setPage(1);
  };

  const handleStatusFilterChange = (filter: SoDRuleStatusFilter) => {
    setStatusFilter(filter);
    setPage(1);
  };

  const handlePageSizeChange = (newSize: number) => {
    setPageSize(newSize);
    setPage(1);
  };

  const handleSort = (column: string) => {
    const col = column as SoDRuleSortColumn;
    setPage(1);
    if (sortBy === col) {
      setSortDir(dir => (dir === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortBy(col);
      setSortDir('asc');
    }
  };

  return {
    items,
    total: query.data?.total ?? 0,
    page,
    pageSize,
    setPage,
    setPageSize: handlePageSizeChange,
    searchValue,
    setSearchValue,
    submittedSearch,
    handleSearch,
    statusFilter,
    setStatusFilter: handleStatusFilterChange,
    sortBy,
    sortDir,
    handleSort,
    loading: tableQueryLoading(query) || governedStatesQuery.isPending,
    isLoading: query.isLoading || governedStatesQuery.isLoading,
    isFetching: query.isFetching || governedStatesQuery.isFetching,
    refetch: async () => {
      await Promise.all([query.refetch(), governedStatesQuery.refetch()]);
    },
    error: (query.error instanceof Error ? query.error.message : '')
      || (governedStatesQuery.error instanceof Error ? governedStatesQuery.error.message : ''),
  };
}
