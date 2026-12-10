import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import {
  workerOperationsApi,
  type WorkerLogQueryParams,
} from '@/features/worker-operations/api/workerOperationsApi';
import type {
  ExecutionQueueItemLogDto,
  PagedResultDto,
} from '@/features/worker-operations/api/workerOperations.dto';
import { logKey, toWorkerLogRow } from '../domain/workerLogPresentation';
import type { WorkerLogRow } from '../domain/workerLog.types';

const DETAIL_PAGE_SIZE = 300;

export type WorkerLogsPageLoader = (
  params: WorkerLogQueryParams,
  signal?: AbortSignal,
) => Promise<PagedResultDto<ExecutionQueueItemLogDto>>;

interface WorkerLogLookupHints {
  executionQueueItemId?: EntityId;
  level?: string;
  search?: string;
}

export function workerLogLookupHints(id: EntityId): WorkerLogLookupHints {
  const value = String(id);
  const first = value.indexOf('|');
  const second = first >= 0 ? value.indexOf('|', first + 1) : -1;
  const third = second >= 0 ? value.indexOf('|', second + 1) : -1;
  const last = value.lastIndexOf('|');
  if (first < 0 || second < 0 || third < 0 || last <= third) return {};

  const executionQueueItemId = value.slice(first + 1, second).trim();
  const level = value.slice(second + 1, third).trim();
  const message = value.slice(third + 1, last).trim();
  const correlationId = value.slice(last + 1).trim();

  return {
    executionQueueItemId: executionQueueItemId || undefined,
    level: level || undefined,
    search: correlationId || message.slice(0, 160) || undefined,
  };
}

export async function fetchWorkerLogById(
  id: EntityId,
  loadPage: WorkerLogsPageLoader = workerOperationsApi.listLogs.bind(workerOperationsApi),
  signal?: AbortSignal,
): Promise<WorkerLogRow> {
  const hints = workerLogLookupHints(id);
  let page = 1;
  let totalPages = 1;

  do {
    signal?.throwIfAborted();
    const result = await loadPage({
      page,
      pageSize: DETAIL_PAGE_SIZE,
      ...hints,
    }, signal);
    const match = result.items.find((item) => logKey(item) === String(id));
    if (match) return toWorkerLogRow(match);

    totalPages = Math.max(1, Math.ceil(result.total / DETAIL_PAGE_SIZE));
    page += 1;
  } while (page <= totalPages);

  throw new Error('El evento solicitado ya no está disponible en el historial de logs.');
}

export function useWorkerLogDetailQuery(
  id: EntityId | null,
  visibleRows: readonly WorkerLogRow[],
) {
  const visibleLog = useMemo(
    () => id ? visibleRows.find((row) => row.id === String(id)) ?? null : null,
    [id, visibleRows],
  );
  const query = useQuery({
    ...DOMAIN_QUERIES.executionQueue.item,
    queryKey: [...DOMAIN_QUERIES.executionQueue.keys.logs, 'item', id ?? ''],
    queryFn: ({ signal }) => {
      if (!id) throw new Error('Identificador de log no válido.');
      return fetchWorkerLogById(id, undefined, signal);
    },
    enabled: Boolean(id && !visibleLog),
  });

  return {
    log: visibleLog ?? query.data ?? null,
    isLoading: Boolean(id && !visibleLog && query.isLoading),
    error: query.error instanceof Error ? query.error.message : '',
  };
}

