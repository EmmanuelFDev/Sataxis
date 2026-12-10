import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import {
  useExecutionQueueRealtime,
  useExecutionQueueRealtimeConnected,
} from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import type {
  ExecutionQueueItemLogDto,
  PagedResultDto,
  QueueMetricsDto,
} from '@/features/worker-operations/api/workerOperations.dto';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { WorkerLogQueryParams } from '@/features/worker-operations/api/workerOperationsApi';
import { mergeLogs, workerLogMatchesFilters } from '../domain/workerLogPresentation';
import { workerLogsQueryKey } from './useWorkerLogsQuery';

export interface WorkerLogsRealtimeOptions {
  onLogsReceived?: (logs: readonly ExecutionQueueItemLogDto[]) => void;
}

export function useWorkerLogsRealtime(
  params: WorkerLogQueryParams,
  options: WorkerLogsRealtimeOptions = {},
) {
  const queryClient = useQueryClient();
  const subscribeRealtime = useExecutionQueueRealtime();
  const realtimeConnected = useExecutionQueueRealtimeConnected();

  useEffect(() => {
    const queryKey = workerLogsQueryKey(params);

    return subscribeRealtime({
      queueMetrics: (metrics) => {
        queryClient.setQueryData<QueueMetricsDto>(DOMAIN_QUERIES.executionQueue.keys.metrics, metrics);
      },
      executionQueueItemLogsChanged: (incoming) => {
        if (!incoming?.length) return;

        const matching = incoming.filter((log) => workerLogMatchesFilters(log, params));
        if (!matching.length) return;
        options.onLogsReceived?.(matching);
        if ((params.page ?? 1) !== 1) return;

        queryClient.setQueryData<PagedResultDto<ExecutionQueueItemLogDto>>(queryKey, (current) => {
          if (!current) return current;
          const currentKeys = new Set(current.items.map((log) => [
            log.timestamp,
            log.executionQueueItemId ?? '',
            log.level,
            log.message,
            log.correlationId ?? '',
          ].join('|')));
          const newCount = matching.filter((log) => !currentKeys.has([
            log.timestamp,
            log.executionQueueItemId ?? '',
            log.level,
            log.message,
            log.correlationId ?? '',
          ].join('|'))).length;
          return {
            ...current,
            items: mergeLogs(matching, current.items).slice(0, params.pageSize ?? 50),
            total: current.total + newCount,
          };
        });
      },
      reconnected: () => {
        void queryClient.invalidateQueries({
          queryKey: ['execution-queue', 'logs'],
          refetchType: 'active',
        });
      },
    });
  }, [options.onLogsReceived, params, queryClient, subscribeRealtime]);

  return {
    realtimeConnected,
    fallbackInterval: realtimeConnected ? false as const : 30_000,
  };
}
