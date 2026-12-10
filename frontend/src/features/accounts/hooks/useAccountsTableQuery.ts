import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { invalidateOrganizationCatalogs } from '@/shared/utils/invalidateOrganizationCatalogs';
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import { useGovernedTerminalTransition } from '@/shared/governed-operations/useGovernedTerminalTransition';
import {
  listAccounts,
  listAccountPersonFilterOptions,
  listAccountTechnicalPlatformFilterOptions,
} from '../api/accountsRepository';
import { applyAccountStates } from '../domain/accountGovernedState';
import type { AccountSortColumn, AccountStatusFilter } from '../domain/accountModel';
import { useAccountGovernedStates } from './useAccountGovernedState';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';

export function useAccountsTableQuery(
  organizationScope?: OrganizationScope,
  initialPageSize = DEFAULT_PAGE_SIZE,
) {
  const queryClient = useQueryClient();
  const tableKey = organizationScope
    ? [...DOMAIN_QUERIES.accounts.keys.organizationScopeTable, organizationScope.type, organizationScope.id, organizationScope.includeDescendants ?? true]
    : DOMAIN_QUERIES.accounts.keys.table;
  const [searchValue, setSearchValue] = useState("");
  const [submittedSearch, setSubmittedSearch] = useState("");
  const [statusFilter, setStatusFilterState] = useState<AccountStatusFilter>("All");
  const [technicalPlatformId, setTechnicalPlatformIdState] = useState('');
  const [personId, setPersonIdState] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSizeState] = useState(initialPageSize);
  const [sortBy, setSortBy] = useState<AccountSortColumn>("username");
  const [sortDir, setSortDir] = useState<"asc" | "desc">("asc");
  const [refreshing, setRefreshing] = useState(false);
  const query = useQuery({
    ...DOMAIN_QUERIES.accounts.table,
    queryKey: [
      ...tableKey,
      page,
      pageSize,
      submittedSearch,
      sortBy,
      sortDir,
      statusFilter,
      technicalPlatformId,
      personId,
    ],
    queryFn: ({ signal }) => listAccounts({
      page,
      pageSize,
      search: submittedSearch || undefined,
      sortBy,
      sortDir,
      status: statusFilter,
      technicalPlatformId: technicalPlatformId || undefined,
      personId: personId || undefined,
      organizationScope,
    }, signal),
  });
  const technicalPlatformsQuery = useQuery({
    ...DOMAIN_QUERIES.technicalPlatforms.select,
    queryKey: [...DOMAIN_QUERIES.technicalPlatforms.keys.select, 'accounts-filter'],
    queryFn: listAccountTechnicalPlatformFilterOptions,
  });
  const technicalPlatformOptions = useMemo(
    () => (technicalPlatformsQuery.data ?? []).map(platform => ({
      value: String(platform.id),
      label: platform.name,
    })),
    [technicalPlatformsQuery.data],
  );
  const peopleQuery = useQuery({
    ...DOMAIN_QUERIES.persons.select,
    queryKey: [...DOMAIN_QUERIES.persons.keys.select, 'accounts-filter'],
    queryFn: listAccountPersonFilterOptions,
  });
  const personOptions = useMemo(
    () => (peopleQuery.data ?? []).map(person => {
      const visibleName = person.visibleName?.trim()
        || [person.firstName, person.lastName].filter(Boolean).join(' ')
        || 'Identidad sin nombre';
      return {
        value: String(person.id),
        label: visibleName,
      };
    }),
    [peopleQuery.data],
  );
  const baseRows = query.data?.items ?? [];
  const visibleAccountIds = useMemo(() => baseRows.map(account => account.id), [baseRows]);
  const governedStatesQuery = useAccountGovernedStates(visibleAccountIds);
  const rows = useMemo(() => applyAccountStates(baseRows, governedStatesQuery.data), [baseRows, governedStatesQuery.data]);
  const trackedOperations = useMemo(
    () => governedStatesQuery.data?.flatMap(item => visibleEntityOperations(item)) ?? [],
    [governedStatesQuery.data],
  );
  const refreshAtTerminal = useCallback(async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.table }),
      invalidateOrganizationCatalogs(queryClient, ['persons', 'technicalRoles', 'technicalPermissions']),
    ]);
  }, [queryClient]);
  useGovernedTerminalTransition(trackedOperations, refreshAtTerminal);
  useEffect(() => { setPage(1); }, [organizationScope?.type, organizationScope?.id, organizationScope?.includeDescendants]);

  function submitSearch(event?: FormEvent<HTMLFormElement>) {
    event?.preventDefault();
    setSubmittedSearch(searchValue.trim());
    setPage(1);
  }

  function searchNow(value: string) {
    setSearchValue(value);
    setSubmittedSearch(value.trim());
    setPage(1);
  }

  function setStatusFilter(value: AccountStatusFilter) {
    setStatusFilterState(value);
    setPage(1);
  }

  function setTechnicalPlatformId(value: string) {
    setTechnicalPlatformIdState(value);
    setPage(1);
  }

  function setPersonId(value: string) {
    setPersonIdState(value);
    setPage(1);
  }

  function setPageSize(value: number) {
    setPageSizeState(value);
    setPage(1);
  }

  function toggleSort(value: AccountSortColumn) {
    setPage(1);
    if (sortBy === value) {
      setSortDir((direction) => direction === "asc" ? "desc" : "asc");
      return;
    }
    setSortBy(value);
    setSortDir("asc");
  }

  async function refresh() {
    setRefreshing(true);
    try { await Promise.all([query.refetch(), governedStatesQuery.refetch()]); }
    finally { setRefreshing(false); }
  }
  const total = query.data?.total ?? 0;
  return {
    rows, total, page, pageSize, pageCount: Math.max(1, Math.ceil(total / pageSize)),
    setPage, setPageSize, searchValue, setSearchValue, submittedSearch, submitSearch, searchNow,
    statusFilter, setStatusFilter,
    technicalPlatformId, setTechnicalPlatformId,
    technicalPlatformOptions,
    technicalPlatformsLoading: technicalPlatformsQuery.isLoading,
    personId, setPersonId,
    personOptions,
    peopleLoading: peopleQuery.isLoading,
    sortBy, sortDir, toggleSort, refresh, refreshing,
    loading: tableQueryLoading(query, refreshing),
    error: (query.error instanceof Error ? query.error.message : '')
      || (governedStatesQuery.error instanceof Error ? governedStatesQuery.error.message : ''),
  };
}
