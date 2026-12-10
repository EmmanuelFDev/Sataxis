import { useEffect } from 'react';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import { DEFAULT_PAGE_SIZE } from '@/shared/pagination';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationCollectionQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { ScheduledQueueOverview } from '../domain/scheduledQueue.types';
import {
  governedOperationFallbackInterval,
  governedOperationRefetchOnMount,
} from '@/shared/governed-operations/governedOperationFallback';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { fetchScheduledQueue } from '../api/scheduledJobsRepository';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import { tableQueryLoading } from '@/shared/query/tableQueryLoading';

export type QueueFilter = 'all' | 'waiting' | 'running' | 'paused' | 'disabled' | 'completed';

export interface UseScheduledQueueQueryOptions {
  initialPage?: number;
  initialPageSize?: number;
}

export const scheduledQueueQueryMeta = governedOperationCollectionQueryMeta<ScheduledQueueOverview, ScheduledQueueItem>(
      'ScheduledJob',
      data => data.items.filter(item => item.source === 'ScheduledJob'),
      (data, scheduledItems) => {
        const replacements = new Map(scheduledItems.map(item => [String(item.id), item]));
        return {
          ...data,
          items: data.items.map(item => item.source === 'ScheduledJob'
            ? replacements.get(String(item.id)) ?? item
            : item),
        };
      },
    );

export function useScheduledQueueQuery(options?: UseScheduledQueueQueryOptions) {
  const queryClient = useQueryClient();
  const [page, setPage] = useRememberedViewState('scheduled-processes:queue:page', options?.initialPage ?? 1);
  const [pageSize, setPageSize] = useRememberedViewState('scheduled-processes:queue:page-size', options?.initialPageSize ?? DEFAULT_PAGE_SIZE);
  const [search, setSearch] = useRememberedViewState('scheduled-processes:queue:search', '');
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'scheduled-processes:queue:sort',
    { field: 'name', direction: 'asc' },
  );
  const [filter, setFilter] = useRememberedViewState<QueueFilter>('scheduled-processes:queue:filter', 'all');

  const query = useQuery({
    queryKey: [...DOMAIN_QUERIES.scheduledJobs.keys.queue, 'page', page, pageSize, search, filter, sort?.field, sort?.direction],
    queryFn: ({ signal }) => fetchScheduledQueue({ page, pageSize, search, filter, sortBy: sort?.field ?? 'name', sortDir: sort?.direction ?? 'asc' }, signal),
    meta: scheduledQueueQueryMeta,
    refetchOnMount: currentQuery =>
      governedOperationRefetchOnMount(
        currentQuery.state.data?.items.flatMap(item => item.governedOperations ?? []),
      ),
    refetchInterval: currentQuery =>
      governedOperationFallbackInterval(
        currentQuery.state.data?.items.flatMap(item => item.governedOperations ?? []),
      ),
    refetchIntervalInBackground: false,
  });

  const rawItems = query.data?.items ?? [];
  const isQueuePaused = Boolean(query.data?.paused);

  useEffect(() => {
    if (query.data && query.data.page !== page) setPage(query.data.page);
  }, [page, query.data, setPage]);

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

  const updateFilter = (nextFilter: QueueFilter) => {
    setPage(1);
    setFilter(nextFilter);
  };

  const refresh = () =>
    queryClient.invalidateQueries({
      queryKey: DOMAIN_QUERIES.scheduledJobs.keys.queue,
    });

  return {
    query,
    pagedItems: rawItems,
    sourceItems: rawItems,
    total: query.data?.total ?? 0,
    page: query.data?.page ?? page,
    pageSize: query.data?.pageSize ?? pageSize,
    search,
    sort,
    filter,
    isQueuePaused,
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
