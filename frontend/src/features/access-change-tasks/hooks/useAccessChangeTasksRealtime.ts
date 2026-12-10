import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import {
  useExecutionQueueRealtime,
  useExecutionQueueRealtimeConnected,
} from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import type { EntityId } from '@/shared/entityId';
import type {
  ExecutionQueueItem,
  ExecutionQueueItemLog,
  ExecutionQueueProgressUpdate,
} from '@/features/worker-operations/workerOperationsTypes';
import type {
  AccessChangeOperationalPage,
  AccessChangeTask,
} from '@/features/access-change-tasks/domain/accessChangeTask.types';
import type {
  AccessRemediationPage,
  AccessRemediationTask,
} from '@/features/access-change-tasks/domain/accessRemediationTask.types';
import type { GovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';

const TERMINAL_QUEUE_STATUSES = new Set(['Completed', 'Failed', 'Cancelled', 'Rejected']);

function sameId(left: EntityId | null | undefined, right: EntityId | null | undefined) {
  return left != null && right != null && String(left) === String(right);
}

function patchModelTaskFromJob(task: AccessChangeTask, job: ExecutionQueueItem): AccessChangeTask {
  if (!sameId(task.id, job.id)) return task;

  return {
    ...task,
    status: job.status,
    startedAt: job.startedAt ?? null,
    finishedAt: job.finishedAt ?? null,
    progressPercent: job.progressPercent,
    progressCurrent: job.progressCurrent,
    progressTotal: job.progressTotal,
    errorMessage: job.errorMessage,
  };
}

function patchModelTaskProgress(
  task: AccessChangeTask,
  update: ExecutionQueueProgressUpdate
): AccessChangeTask {
  if (!sameId(task.id, update.queueItemId)) return task;

  return {
    ...task,
    status: update.status,
    progressPercent: update.progressPercent,
    progressCurrent: update.progressCurrent,
    progressTotal: update.progressTotal,
  };
}

function patchRemediationTaskFromJob(
  task: AccessRemediationTask,
  job: ExecutionQueueItem
): AccessRemediationTask {
  if (!sameId(task.executionQueueItemId, job.id)) return task;

  return {
    ...task,
    executionQueueStatus: job.status,
    executionProgressPercent: job.progressPercent,
    executionProgressMessage: job.progressMessage,
    executionErrorMessage: job.errorMessage,
  };
}

function patchRemediationTaskProgress(
  task: AccessRemediationTask,
  update: ExecutionQueueProgressUpdate
): AccessRemediationTask {
  if (!sameId(task.executionQueueItemId, update.queueItemId)) return task;

  return {
    ...task,
    executionQueueStatus: update.status,
    executionProgressPercent: update.progressPercent,
    executionProgressMessage: update.progressMessage,
  };
}

export interface UseAccessChangeTasksRealtimeProps {
  selectedModelTaskId?: EntityId | null;
  selectedRemediationTaskId?: EntityId | null;
  selectedWorkerJobId?: EntityId | null;
}

export function useAccessChangeTasksRealtime({
  selectedModelTaskId = null,
  selectedRemediationTaskId = null,
  selectedWorkerJobId = null,
}: UseAccessChangeTasksRealtimeProps = {}) {
  const queryClient = useQueryClient();
  const subscribeRealtime = useExecutionQueueRealtime();
  const realtimeConnected = useExecutionQueueRealtimeConnected();
  const fallbackInterval = realtimeConnected ? false : 30_000;

  useEffect(() => {
    const patchModelTables = (
      patchTask: (task: AccessChangeTask) => AccessChangeTask
    ) => {
      queryClient.setQueriesData<AccessChangeOperationalPage>(
        { queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.table },
        (current) => current
          ? { ...current, items: current.items.map(patchTask) }
          : current
      );
    };

    const patchRemediationTables = (
      patchTask: (task: AccessRemediationTask) => AccessRemediationTask
    ) => {
      queryClient.setQueriesData<AccessRemediationPage>(
        { queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.table },
        (current) => current
          ? { ...current, items: current.items.map(patchTask) }
          : current
      );
    };

    const patchSelectedDetailsFromJob = (job: ExecutionQueueItem) => {
      if (selectedModelTaskId && sameId(selectedModelTaskId, job.id)) {
        queryClient.setQueryData<AccessChangeTask>(
          DOMAIN_QUERIES.accessChangeTasks.keys.item(selectedModelTaskId),
          (current) => current ? patchModelTaskFromJob(current, job) : current
        );
      }

      if (selectedRemediationTaskId) {
        queryClient.setQueryData<AccessRemediationTask>(
          DOMAIN_QUERIES.accessRemediationTasks.keys.item(selectedRemediationTaskId),
          (current) => current ? patchRemediationTaskFromJob(current, job) : current
        );
      }
    };

    const patchSelectedDetailsFromProgress = (update: ExecutionQueueProgressUpdate) => {
      if (selectedModelTaskId && sameId(selectedModelTaskId, update.queueItemId)) {
        queryClient.setQueryData<AccessChangeTask>(
          DOMAIN_QUERIES.accessChangeTasks.keys.item(selectedModelTaskId),
          (current) => current ? patchModelTaskProgress(current, update) : current
        );
      }

      if (selectedRemediationTaskId) {
        queryClient.setQueryData<AccessRemediationTask>(
          DOMAIN_QUERIES.accessRemediationTasks.keys.item(selectedRemediationTaskId),
          (current) => current ? patchRemediationTaskProgress(current, update) : current
        );
      }
    };

    // Los detalles y eventos sólo se reconcilian desde el servidor cuando el
    // trabajo termina o la conexión se recupera. El progreso normal se parchea.
    const refreshSelectedDetail = () => {
      if (selectedModelTaskId) {
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.item(selectedModelTaskId),
          refetchType: 'active',
        });
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.events(selectedModelTaskId),
          refetchType: 'active',
        });
      }

      if (selectedRemediationTaskId) {
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.item(selectedRemediationTaskId),
          refetchType: 'active',
        });
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.events(selectedRemediationTaskId),
          refetchType: 'active',
        });
      }
    };

    const handleWorkerJobsChanged = (changedJobs: ExecutionQueueItem[]) => {
      if (changedJobs.length === 0) return;

      changedJobs.forEach((job) => {
        patchModelTables((task) => patchModelTaskFromJob(task, job));
        patchRemediationTables((task) => patchRemediationTaskFromJob(task, job));
        patchSelectedDetailsFromJob(job);
      });

      // Al finalizar cambian agrupaciones, totales y capacidades calculadas por
      // backend. Reconciliar sólo entonces, manteniendo las filas visibles.
      if (changedJobs.some((job) => TERMINAL_QUEUE_STATUSES.has(job.status))) {
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.table,
          refetchType: 'active',
        });
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.table,
          refetchType: 'active',
        });
        refreshSelectedDetail();
      }
    };

    const handleWorkerProgressChanged = (update: ExecutionQueueProgressUpdate) => {
      patchModelTables((task) => patchModelTaskProgress(task, update));
      patchRemediationTables((task) => patchRemediationTaskProgress(task, update));
      patchSelectedDetailsFromProgress(update);
    };

    const handleWorkerLogsChanged = (changedLogs: ExecutionQueueItemLog[]) => {
      if (selectedModelTaskId && changedLogs.some((l) => l.executionQueueItemId === selectedModelTaskId)) {
        void queryClient.invalidateQueries({
          queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.events(selectedModelTaskId),
          refetchType: 'active',
        });
      }
    };

    const handleReconnect = () => {
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain,
        refetchType: 'active',
      });
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain,
        refetchType: 'active',
      });
    };

    const handleGovernedDelta = (delta: GovernedOperationsDelta) => {
      const selectedIds = new Set(
        [selectedModelTaskId, selectedRemediationTaskId, selectedWorkerJobId]
          .filter((id): id is EntityId => id != null)
          .map(String),
      );
      if (delta.changes.some(change => change.operationId && selectedIds.has(change.operationId))) {
        refreshSelectedDetail();
      }
    };

    return subscribeRealtime({
      governedOperationsDelta: handleGovernedDelta,
      executionQueueJobsChanged: handleWorkerJobsChanged,
      executionQueueProgressChanged: handleWorkerProgressChanged,
      executionQueueItemLogsChanged: handleWorkerLogsChanged,
      reconnected: handleReconnect,
    });
  }, [queryClient, subscribeRealtime, selectedModelTaskId, selectedRemediationTaskId, selectedWorkerJobId]);

  return {
    realtimeConnected,
    fallbackInterval,
  };
}
