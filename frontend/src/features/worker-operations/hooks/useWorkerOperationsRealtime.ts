import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { DOMAIN_DEPENDENCY_GRAPH } from '@/shared/utils/domainDependencyGraph';
import { useExecutionQueueRealtime, useExecutionQueueRealtimeConnected } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import type { ExecutionQueueItemDto, PagedResultDto } from '../api/workerOperations.dto';
import type { ExecutionQueueProgressUpdate } from '../workerOperationsTypes';

const queries = DOMAIN_QUERIES.executionQueue;
const personFunctionEntities = new Set([
  'Person',
  'PersonAgileRoleAssignment',
  'AgileTribe',
  'AgileSquad',
  'AgileChapter',
  'AgileGuild',
  'OrganizationUnit',
  'TechnicalPlatform',
  'BusinessApplication',
]);

export interface UseWorkerOperationsRealtimeProps {
  items?: ExecutionQueueItemDto[];
  selectedItem?: ExecutionQueueItemDto | null;
}

export function useWorkerOperationsRealtime({
  items = [],
  selectedItem = null,
}: UseWorkerOperationsRealtimeProps = {}) {
  const queryClient = useQueryClient();
  const subscribeRealtime = useExecutionQueueRealtime();
  const realtimeConnected = useExecutionQueueRealtimeConnected();
  const fallbackInterval = realtimeConnected ? 120_000 : 30_000;

  // Invalida dependencias funcionales cuando un trabajo relevante termina
  const completedFunctionChanges = [...items, ...(selectedItem ? [selectedItem] : [])]
    .filter(item => personFunctionEntities.has(item.entityType) && ['Completed', 'Failed', 'Cancelled'].includes(item.status))
    .map(item => `${item.id}:${item.status}:${item.finishedAt ?? ''}:${item.attempts}`)
    .sort()
    .join('|');

  useEffect(() => {
    if (!completedFunctionChanges) return;
    for (const queryKey of DOMAIN_DEPENDENCY_GRAPH.responsibles) {
      void queryClient.invalidateQueries({ queryKey });
    }
    void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.domain });
  }, [completedFunctionChanges, queryClient]);

  useEffect(() => {
    const patchTables = (changedItems: ExecutionQueueItemDto[]) => {
      if (changedItems.length === 0) return;
      const changedById = new Map(changedItems.map(item => [String(item.id), item]));
      queryClient.setQueriesData<PagedResultDto<ExecutionQueueItemDto>>(
        { queryKey: queries.keys.table },
        current => {
          if (!current) return current;
          let changed = false;
          const nextItems = current.items.map(item => {
            const update = changedById.get(String(item.id));
            if (!update) return item;
            changed = true;
            return {
              ...item,
              ...update,
              changeContext: update.changeContext ?? item.changeContext,
              actionCapabilities: update.actionCapabilities ?? item.actionCapabilities,
            };
          });
          return changed ? { ...current, items: nextItems } : current;
        },
      );
    };

    const patchItem = (changedItem: ExecutionQueueItemDto) => {
      queryClient.setQueryData<ExecutionQueueItemDto>(
        queries.keys.item(changedItem.id),
        current => current ? {
          ...current,
          ...changedItem,
          changeContext: changedItem.changeContext ?? current.changeContext,
          actionCapabilities: changedItem.actionCapabilities ?? current.actionCapabilities,
        } : current,
      );
    };

    const patchProgress = (update: ExecutionQueueProgressUpdate) => {
      const updateItem = (item: ExecutionQueueItemDto): ExecutionQueueItemDto => ({
        ...item,
        status: update.status,
        progressPercent: update.progressPercent,
        progressCurrent: update.progressCurrent,
        progressTotal: update.progressTotal,
        progressMessage: update.progressMessage,
        lastProgressAt: update.occurredAt,
      });
      queryClient.setQueriesData<PagedResultDto<ExecutionQueueItemDto>>(
        { queryKey: queries.keys.table },
        current => {
          if (!current) return current;
          let changed = false;
          const nextItems = current.items.map(item => {
            if (String(item.id) !== String(update.queueItemId)) return item;
            changed = true;
            return updateItem(item);
          });
          return changed ? { ...current, items: nextItems } : current;
        },
      );
      queryClient.setQueryData<ExecutionQueueItemDto>(
        queries.keys.item(update.queueItemId),
        current => current ? updateItem(current) : current,
      );
    };

    const refreshJobs = (changedItems: ExecutionQueueItemDto[]) => {
      patchTables(changedItems);
      for (const changedItem of changedItems) {
        patchItem(changedItem);
        const itemKey = queries.keys.item(changedItem.id);
        if (queryClient.getQueryState(itemKey)) {
          // El canal no contiene capacidades de la persona. Conservar la última
          // respuesta autenticada hasta recibir la nueva, sin vaciar el menú ni
          // mezclar un estado nuevo con permisos de otra fotografía.
          void queryClient.invalidateQueries({ queryKey: itemKey });
        }
        void queryClient.invalidateQueries({
          queryKey: queries.keys.trace(changedItem.id),
          refetchType: 'active',
        });
      }
      const hasTerminalChange = changedItems.some(item =>
        ['Completed', 'Failed', 'Cancelled', 'Rejected'].includes(item.status));
      if (hasTerminalChange) {
        void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain, refetchType: 'active' });
        void queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain, refetchType: 'active' });
      }
    };

    const refreshAfterReconnect = () => {
      // Reconciliar sólo datos operativos visibles. `settings` pertenece a otra
      // fuente de verdad y no cambia por una reconexión del canal de trabajos.
      void queryClient.invalidateQueries({ queryKey: queries.keys.table, refetchType: 'active' });
      void queryClient.invalidateQueries({ queryKey: queries.keys.metrics, refetchType: 'active' });
    };

    return subscribeRealtime({
      queueMetrics: (payload) => {
        queryClient.setQueryData(queries.keys.metrics, payload);
      },
      executionQueueJobsChanged: refreshJobs,
      executionQueueProgressChanged: patchProgress,
      executionQueueItemLogsChanged: (changedLogs) => {
        const changedItemIds = new Set(
          changedLogs.map(log => String(log.executionQueueItemId)),
        );
        for (const changedItemId of changedItemIds) {
          void queryClient.invalidateQueries({
            queryKey: [...queries.keys.logs, changedItemId],
            refetchType: 'active',
          });
        }
      },
      reconnected: refreshAfterReconnect,
    });
  }, [queryClient, subscribeRealtime]);

  return {
    realtimeConnected,
    fallbackInterval,
  };
}
