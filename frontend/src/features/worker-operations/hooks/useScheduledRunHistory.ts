import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval } from '@/shared/governed-operations/governedOperationFallback';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { EntityId } from '@/shared/entityId';
import { fetchScheduledJobRuns } from '../api/scheduledJobsRepository';
import type { ScheduledJobRun, ScheduledJobRunHistory } from '../domain/scheduledJob.types';

export function useScheduledRunHistory(jobId: EntityId | string | null | undefined, open = true) {
  const currentJobId = (jobId ? String(jobId) : '') as EntityId;
  const [navigation, setNavigation] = useState({
    jobId: currentJobId,
    page: 1,
    pageSize: 20,
    sort: null as ColumnSort | null,
  });

  const current =
    navigation.jobId === currentJobId
      ? navigation
      : { ...navigation, jobId: currentJobId, page: 1, sort: null };
  const { page, pageSize, sort } = current;

  const query = useQuery<ScheduledJobRunHistory>({
    ...DOMAIN_QUERIES.scheduledJobRuns.table,
    queryKey: [...DOMAIN_QUERIES.scheduledJobRuns.keys.table, currentJobId, page, pageSize, sort],
    enabled: open && Boolean(currentJobId),
    meta: governedOperationPagedRefreshQueryMeta<ScheduledJobRun, ScheduledJobRunHistory>('ScheduledJob'),
    refetchOnMount: 'always',
    refetchInterval: currentQuery => open
      ? governedOperationFallbackInterval(currentQuery.state.data?.items.flatMap(item => item.pendingOperations ?? []))
      : false,
    refetchIntervalInBackground: false,
    queryFn: ({ signal }) =>
      fetchScheduledJobRuns(
        currentJobId,
        page,
        pageSize,
        sort?.field,
        sort?.direction, signal
      ),
  });

  const items: ScheduledJobRun[] = query.data?.items ?? [];
  const total = query.data?.total ?? 0;
  const jobInfo = query.data
    ? {
        jobId: query.data.jobId,
        name: query.data.name,
        module: query.data.module,
        status: query.data.status,
      }
    : null;

  return {
    query,
    items,
    total,
    page: query.data?.page ?? page,
    pageSize,
    sort,
    jobInfo,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error instanceof Error ? query.error.message : '',
    changePage: (next: number, size: number) =>
      setNavigation({ ...current, page: next, pageSize: size }),
    changeSort: (next: ColumnSort | null) =>
      setNavigation({ ...current, page: 1, sort: next }),
  };
}
