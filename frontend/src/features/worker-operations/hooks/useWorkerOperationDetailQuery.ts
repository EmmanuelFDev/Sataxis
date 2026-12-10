import { useQuery } from '@tanstack/react-query';
import { useRef } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { ApiError } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ExecutionQueueItemDto } from '../api/workerOperations.dto';

const queries = DOMAIN_QUERIES.executionQueue;

export function useWorkerOperationDetailQuery(
  id: EntityId | null,
  options: { refetchInterval?: number } = {}
) {
  const query = useQuery<ExecutionQueueItemDto>({
    queryKey: queries.keys.item(id ?? ''),
    queryFn: ({ signal }) => workerOperationsApi.getItem(id!, signal),
    enabled: Boolean(id),
    ...queries.item,
    staleTime: 0,
    refetchOnMount: 'always',
    refetchInterval: options.refetchInterval ?? 30_000,
  });
  const freshRead = useRef({ id, ready: false });
  if (freshRead.current.id !== id) freshRead.current = { id, ready: false };
  if (query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching) freshRead.current.ready = true;

  const isNotFound = query.error instanceof ApiError && query.error.status === 404;
  const isAccessDenied = query.error instanceof ApiError && (query.error.status === 401 || query.error.status === 403);

  const errorMessage = query.isError || query.isRefetchError
    ? isNotFound
      ? 'El trabajo no existe o ya no está disponible.'
      : `No se pudo cargar el detalle del trabajo. ${query.error instanceof Error ? query.error.message : ''}`
    : '';

  return {
    ...query,
    data: freshRead.current.ready ? query.data : undefined,
    item: freshRead.current.ready ? query.data ?? null : null,
    isLoading: !freshRead.current.ready && (query.isLoading || query.isFetching),
    isNotFound,
    isAccessDenied,
    errorMessage,
  };
}
