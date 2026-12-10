import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { QueryKey } from '@tanstack/react-query';
import { useCallback, useMemo } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ExecutionQueueBulkActionResultDto, QueueAction } from '../api/workerOperations.dto';
import type { ExecutionQueueItemDto, PagedResultDto } from '../api/workerOperations.dto';
import { useToastNotification } from '@/shared/hooks/useToastNotification';

const queries = DOMAIN_QUERIES.executionQueue;

export interface ExecuteItemActionParams {
  id: EntityId;
  action: QueueAction;
  reason?: string;
}

export interface ExecuteBulkItemActionParams {
  ids: EntityId[];
  action: QueueAction;
  reason?: string;
}

interface WorkerQueueTableScope {
  status?: string;
  queueName?: string;
}

function workerQueueTableScope(queryKey: QueryKey): WorkerQueueTableScope {
  const filters = queryKey[queries.keys.table.length + 2];
  if (!filters || typeof filters !== 'object' || Array.isArray(filters)) return {};
  const record = filters as Record<string, unknown>;
  return {
    status: typeof record.status === 'string' ? record.status : undefined,
    queueName: typeof record.queueName === 'string' ? record.queueName : undefined,
  };
}

function belongsToWorkerQueueScope(item: ExecutionQueueItemDto, queryKey: QueryKey): boolean {
  const scope = workerQueueTableScope(queryKey);
  const statuses = scope.status
    ?.split(',')
    .map(status => status.trim())
    .filter(Boolean) ?? [];

  return (statuses.length === 0 || statuses.includes(item.status))
    && (!scope.queueName || item.queueName === scope.queueName);
}

export function useWorkerOperationActions() {
  const queryClient = useQueryClient();
  const { notifyPromise } = useToastNotification();

  const mutation = useMutation({
    mutationFn: async ({ id, action, reason }: ExecuteItemActionParams) => {
      return workerOperationsApi.executeItemAction(id, action, reason);
    },
    onSuccess: async (_data, variables) => {
      await queryClient.invalidateQueries({ queryKey: queries.keys.domain });
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain });
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain });
      if (variables.action === 'cancel') {
        await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain });
      }
      if (variables.id) {
        await queryClient.invalidateQueries({ queryKey: queries.keys.item(variables.id) });
        await queryClient.invalidateQueries({ queryKey: queries.keys.trace(variables.id) });
      }
    },
  });

  const bulkMutation = useMutation({
    mutationFn: async ({ ids, action, reason }: ExecuteBulkItemActionParams): Promise<ExecutionQueueBulkActionResultDto> => {
      const result = await notifyPromise(
        workerOperationsApi.executeBulkAction(ids, action, reason),
        {
          loading: 'Aplicando acción masiva...',
          success: 'Se aplicó la acción a la cola. Consulte el resultado de cada trabajo.',
          errorMessage: 'No se pudo aplicar la acción masiva',
        },
      );
      if (result === false) throw new Error('La acción masiva fue cancelada.');
      return result;
    },
    onSuccess: async (result, { action }) => {
      const updatedItemsById = new Map(
        result.items.map((item) => [String(item.id), item]),
      );

      for (const [queryKey, cachedPage] of queryClient.getQueriesData<PagedResultDto<ExecutionQueueItemDto>>({
        queryKey: queries.keys.table,
      })) {
        if (!cachedPage) continue;

        let changed = false;
        let removedCount = 0;
        const nextItems = cachedPage.items.flatMap((item) => {
          const updatedItem = updatedItemsById.get(String(item.id));
          if (!updatedItem) return [item];
          changed = true;
          if (belongsToWorkerQueueScope(updatedItem, queryKey)) return [updatedItem];
          removedCount += 1;
          return [];
        });

        if (changed) {
          queryClient.setQueryData<PagedResultDto<ExecutionQueueItemDto>>(queryKey, {
            ...cachedPage,
            items: nextItems,
            total: Math.max(0, cachedPage.total - removedCount),
          });
        }
      }

      result.items.forEach((item) => {
        const itemKey = queries.keys.item(item.id);
        if (queryClient.getQueryState(itemKey)) {
          queryClient.setQueryData<ExecutionQueueItemDto>(itemKey, item);
        }
      });

      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queries.keys.domain }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain }),
        queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
        ...(action === 'cancel' ? [queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain })] : []),
      ]);
    },
  });

  const reset = useCallback(() => {
    mutation.reset();
    bulkMutation.reset();
  }, [bulkMutation.reset, mutation.reset]);

  const error = mutation.error instanceof Error
    ? mutation.error.message
    : bulkMutation.error instanceof Error
      ? bulkMutation.error.message
      : '';

  return useMemo(() => ({
    executeAction: mutation.mutateAsync,
    executeBulkAction: bulkMutation.mutateAsync,
    isProcessing: mutation.isPending || bulkMutation.isPending,
    error,
    reset,
  }), [
    bulkMutation.isPending,
    bulkMutation.mutateAsync,
    error,
    mutation.isPending,
    mutation.mutateAsync,
    reset,
  ]);
}
