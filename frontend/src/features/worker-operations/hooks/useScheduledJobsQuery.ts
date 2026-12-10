import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { useEffect, useMemo } from 'react';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { PagedResult } from '@/services/api';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { fetchScheduledJobs, loadScheduledJobRecords } from '../api/scheduledJobsRepository';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export type ScheduledJobsFilter =
  | 'all'
  | 'waiting'
  | 'running'
  | 'paused'
  | 'disabled'
  | 'completed'
  | 'active'
  | 'inactive';

export interface UseScheduledJobsQueryOptions {
  initialPage?: number;
  initialPageSize?: number;
}

export function useScheduledJobsQuery(options?: UseScheduledJobsQueryOptions) {
  const queryClient = useQueryClient();
  const [page, setPage] = useRememberedViewState('scheduled-processes:scheduled:page', options?.initialPage ?? 1);
  const [pageSize, setPageSize] = useRememberedViewState('scheduled-processes:scheduled:page-size', options?.initialPageSize ?? DEFAULT_PAGE_SIZE);
  const [search, setSearch] = useRememberedViewState('scheduled-processes:scheduled:search', '');
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'scheduled-processes:scheduled:sort',
    { field: 'name', direction: 'asc' },
  );
  const [filter, setFilter] = useRememberedViewState<ScheduledJobsFilter>('scheduled-processes:scheduled:filter', 'all');

  const { isEnabled, status } = useMemo(() => {
    if (filter === 'active') return { isEnabled: true, status: undefined };
    if (filter === 'inactive') return { isEnabled: false, status: undefined };
    if (filter === 'waiting') return { isEnabled: true, status: 'Idle' };
    if (filter === 'running') return { isEnabled: undefined, status: 'Running' };
    if (filter === 'paused') return { isEnabled: undefined, status: 'Paused' };
    if (filter === 'disabled') return { isEnabled: false, status: undefined };
    if (filter === 'completed') return { isEnabled: undefined, status: 'Completed' };
    return { isEnabled: undefined, status: undefined };
  }, [filter]);

  const queryKey = useMemo(
    () => [...DOMAIN_QUERIES.scheduledJobs.keys.table, page, pageSize, search, sort, filter],
    [page, pageSize, search, sort, filter],
  );

  const query = useQuery({
    ...DOMAIN_QUERIES.scheduledJobs.table,
    queryKey,
    queryFn: ({ signal }) =>
      fetchScheduledJobs(page, pageSize, {
        search: search.trim() || undefined,
        sortBy: sort?.field,
        sortDir: sort?.direction,
        isEnabled,
        status,
      }, signal),
    meta: governedOperationPagedQueryMeta<ScheduledJob, PagedResult<ScheduledJob>>('ScheduledJob', loadScheduledJobRecords),
    refetchOnMount: currentQuery =>
      governedOperationRefetchOnMount(
        currentQuery.state.data?.items.flatMap(item => visibleEntityOperations(item)),
      ),
    refetchInterval: currentQuery =>
      governedOperationFallbackInterval(
        currentQuery.state.data?.items.flatMap(item => visibleEntityOperations(item)),
      ),
    refetchIntervalInBackground: false,
  });

  useEffect(() => {
    if (query.data) {
      setPage(current =>
        Math.min(current, Math.max(1, Math.ceil(query.data.total / pageSize))),
      );
    }
  }, [query.data, pageSize]);

  const items = useMemo<ScheduledJob[]>(() => query.data?.items ?? [], [query.data?.items]);
  const total = query.data?.total ?? 0;

  const changePage = (next: number, size: number) => {
    setPage(next);
    setPageSize(size);
  };

  const changeSort = (field: string) => {
    setPage(1);
    setSort(previous => nextColumnSort(previous, field));
  };

  const updateSearch = (term: string) => {
    setPage(1);
    setSearch(term);
  };

  const updateFilter = (nextFilter: ScheduledJobsFilter) => {
    setPage(1);
    setFilter(nextFilter);
  };

  const refresh = () =>
    queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.scheduledJobs.keys.table,
    });

  return {
    query,
    items,
    total,
    page,
    pageSize,
    search,
    sort,
    filter,
    loading: tableQueryLoading(query),
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error instanceof Error ? query.error.message : '',
    changePage,
    changeSort,
    setSearch: updateSearch,
    setFilter: updateFilter,
    refresh,
  };
}
