import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi, type WorkerQueueQueryParams } from '../api/workerOperationsApi';
import type { ExecutionQueueItemDto, PagedResultDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function useWorkerQueueQuery(
  params: WorkerQueueQueryParams = {},
  options: { refetchInterval?: number } = {}
) {
  const page = params.page ?? 1;
  const pageSize = params.pageSize ?? 20;
  const search = params.search ?? '';
  const status = params.status ?? '';
  const queueName = params.queueName ?? '';
  const from = params.from ?? '';
  const to = params.to ?? '';
  const sortBy = params.sortBy ?? '';
  const sortDir = params.sortDir ?? 'asc';

  return useQuery<PagedResultDto<ExecutionQueueItemDto>>({
    queryKey: [
      ...queries.keys.table,
      page,
      pageSize,
      { search, status, queueName, from, to },
      { field: sortBy, direction: sortDir },
    ],
    queryFn: ({ signal }) =>
      workerOperationsApi.listQueue({
        page,
        pageSize,
        search,
        status,
        queueName,
        from,
        to,
        sortBy,
        sortDir,
      }, signal),
    ...queries.table,
    refetchInterval: options.refetchInterval ?? 30_000,
  });
}
