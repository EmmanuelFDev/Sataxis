import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  workerOperationsApi,
  type WorkerLogQueryParams,
} from '@/features/worker-operations/api/workerOperationsApi';
import type {
  ExecutionQueueItemLogDto,
  PagedResultDto,
} from '@/features/worker-operations/api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function workerLogsQueryKey(params: WorkerLogQueryParams) {
  return [
    ...queries.keys.logs,
    params.page ?? 1,
    params.pageSize ?? 50,
    {
      search: params.search ?? '',
      level: params.level ?? '',
      status: params.status ?? '',
      queueName: params.queueName ?? '',
      from: params.from ?? '',
      to: params.to ?? '',
      executionQueueItemId: params.executionQueueItemId ?? '',
      sortBy: params.sortBy ?? '',
      sortDir: params.sortDir ?? '',
    },
  ] as const;
}

export function useWorkerLogsQuery(
  params: WorkerLogQueryParams,
  options: { refetchInterval?: number | false } = {}
) {
  return useQuery<PagedResultDto<ExecutionQueueItemLogDto>>({
    queryKey: workerLogsQueryKey(params),
    queryFn: ({ signal }) => workerOperationsApi.listLogs(params, signal),
    ...queries.table,
    placeholderData: keepPreviousData,
    refetchInterval: options.refetchInterval ?? 30_000,
  });
}
