import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ExecutionQueueItemLogDto, PagedResultDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function useWorkerOperationLogsQuery(
  id: EntityId | null,
  page: number = 1,
  pageSize: number = 30,
  options: { refetchInterval?: number; enabled?: boolean } = {}
) {
  const isEnabled = Boolean(id) && (options.enabled ?? true);

  const query = useQuery<PagedResultDto<ExecutionQueueItemLogDto>>({
    queryKey: [...queries.keys.logs, id, page, pageSize],
    queryFn: ({ signal }) => workerOperationsApi.listItemLogs(id!, { page, pageSize }, signal),
    enabled: isEnabled,
    ...queries.item,
    refetchInterval: options.refetchInterval ?? 30_000,
  });

  const errorMessage = query.isError
    ? `No se pudieron cargar los eventos del trabajo. ${query.error instanceof Error ? query.error.message : ''}`
    : '';

  return {
    ...query,
    logs: query.data?.items ?? [],
    total: query.data?.total ?? 0,
    errorMessage,
  };
}
