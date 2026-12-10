import { useEffect, useState, type FormEvent } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '../../../shared/constants/queryKeys';
import type { ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import { getPerson, listPeople } from '../api/peopleRepository';
import type { PersonStatusFilter } from '../api/personContracts';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { Person } from '../domain/types/personTypes';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';
import { PERSON_GOVERNED_REALTIME_CHANGE_TYPES } from '../domain/personGovernedRealtime';

export function usePeopleQuery(enabled: boolean) {
  const [search, setSearch] = useState('');
  const [submittedSearch, setSubmittedSearch] = useState('');
  const [statusFilter, setStatusFilterState] = useState<PersonStatusFilter>('All');
  const [costCenterFilter, setCostCenterFilterState] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [sort, setSort] = useState<ColumnSort | null>(null);
  const query = useQuery({
    ...DOMAIN_QUERIES.persons.table,
    queryKey: [...DOMAIN_QUERIES.persons.keys.table, page, pageSize, submittedSearch, statusFilter, costCenterFilter, sort],
    enabled,
    queryFn: ({ signal }) => listPeople(page, pageSize, submittedSearch, statusFilter, costCenterFilter, sort, undefined, undefined, signal),
    meta: governedOperationPagedQueryMeta<Person>(
      'Person',
      ids => Promise.all(ids.map(item => getPerson(item))),
      PERSON_GOVERNED_REALTIME_CHANGE_TYPES,
    ),
    refetchOnMount: (currentQuery) => governedOperationRefetchOnMount(
      currentQuery.state.data?.items.flatMap(person => person.pendingOperations),
      currentQuery.state.isInvalidated,
    ),
    refetchInterval: (currentQuery) => governedOperationFallbackInterval(
      currentQuery.state.data?.items.flatMap(person => person.pendingOperations),
    ),
    refetchIntervalInBackground: false,
  });
  const total = query.data?.total ?? 0;
  useEffect(() => {
    if (query.data) setPage(current => Math.min(current, Math.max(1, Math.ceil(query.data.total / pageSize))));
  }, [query.data, pageSize]);

  function submitSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPage(1);
    setSubmittedSearch(search);
    if (page === 1 && submittedSearch === search) void query.refetch();
  }
  function searchPeople(value: string) { setSearch(value); setPage(1); setSubmittedSearch(value); }
  function setStatusFilter(value: PersonStatusFilter) { setPage(1); setStatusFilterState(value); }
  function setCostCenterFilter(value: string) { setPage(1); setCostCenterFilterState(value); }
  function changeSort(value: ColumnSort | null) { setPage(1); setSort(value); }
  const pagination = {
    page, pageSize, total, totalPages: Math.max(1, Math.ceil(total / pageSize)),
    onPageChange(nextPage: number, nextSize: number) { setPageSize(nextSize); setPage(nextSize === pageSize ? nextPage : 1); },
  };
  return {
    error: query.error instanceof Error ? query.error.message : '', costCenterFilter,
    loading: tableQueryLoading(query), people: query.data?.items ?? [], pagination, sort, changeSort,
    refresh: () => { if (enabled) void query.refetch(); },
    search, searchPeople, setSearch, setCostCenterFilter, setStatusFilter, statusFilter, submitSearch,
  };
}
