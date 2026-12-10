import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationIdsRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_REALTIME_ENTITY_TYPES } from '@/shared/governed-operations/governedResourceState.types';
import { workerOperationsApi } from '@/features/worker-operations/api/workerOperationsApi';
import type { RetryExecutionQueueDescendantsRequest } from '@/features/worker-operations/api/workerOperations.dto';
import type {
  ExecutionQueueItemDto,
  ExecutionQueueRetryPlan,
} from '@/features/worker-operations/api/workerOperations.dto';
import { useAccessChangeTaskDetailQuery } from '@/features/access-change-tasks/hooks/useAccessChangeTaskDetailQuery';
import type { EntityOperationTarget } from '@/shared/governed-operations/EntityOperationContext';
import { useGovernedOperationsRealtimeConnected } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';

export function useEntityOperation(target: EntityOperationTarget) {
  const operation = 'operation' in target ? target.operation : undefined;
  const isModelChangeRequest = operation?.jobType === 'ModelChangeRequest';
  const canManage = 'operation' in target ? target.operation.canManageFromContext !== false : target.canManageFromContext !== false;
  const taskId = 'taskId' in target ? target.taskId : target.operation.taskId;
  const client = useQueryClient();
  const realtimeConnected = useGovernedOperationsRealtimeConnected();
  const needsRefresh = (status: string, pending: number, running: number) => !realtimeConnected && (
    ['Running', 'Queued', 'Retry'].includes(status) || (status === 'Paused' && (operation?.isPending ?? true)) || pending + running > 0
  );
  const root = useQuery({
    queryKey: DOMAIN_QUERIES.executionQueue.keys.item(taskId),
    queryFn: ({ signal }) => workerOperationsApi.getItem(taskId, signal),
    enabled: !isModelChangeRequest,
    ...DOMAIN_QUERIES.executionQueue.item,
    meta: governedOperationIdsRefreshQueryMeta<ExecutionQueueItemDto>(
      GOVERNED_REALTIME_ENTITY_TYPES,
      item => [item.id],
    ),
    refetchOnMount: 'always',
    refetchIntervalInBackground: false,
    refetchInterval: query => query.state.data && needsRefresh(query.state.data.status,
      query.state.data.childSummary?.pending ?? 0, query.state.data.childSummary?.running ?? 0) ? 5000 : false,
  });
  const shouldPollModel = isModelChangeRequest
    ? needsRefresh(operation.status, operation.childSummary.active, 0)
    : root.data && needsRefresh(root.data.status, root.data.childSummary?.pending ?? 0, root.data.childSummary?.running ?? 0);
  const fallbackInterval = shouldPollModel ? 5000 : false;
  const entitySequence = root.data?.entitySequence ?? operation?.entitySequence;
  const model = useAccessChangeTaskDetailQuery(operation?.taskKind === 'WorkerTask' ? null : taskId,
    operation?.taskKind !== 'WorkerTask' && (isModelChangeRequest || entitySequence != null), fallbackInterval);
  const plan = useQuery({
    queryKey: DOMAIN_QUERIES.executionQueue.keys.retryPlan(taskId),
    queryFn: ({ signal }) => workerOperationsApi.getRetryPlan(taskId, signal),
    enabled: canManage && Boolean(root.data && (entitySequence != null || root.data.jobType === 'AccessModelPersonReconciliation')
      && getDerivedFailureCounts(root.data.childSummary).attention > 0),
    staleTime: 0,
    refetchInterval: fallbackInterval,
    refetchIntervalInBackground: false,
    meta: governedOperationIdsRefreshQueryMeta<ExecutionQueueRetryPlan>(
      GOVERNED_REALTIME_ENTITY_TYPES,
      () => [taskId],
    ),
  });
  const refresh = async () => {
    const requests = [
      client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(taskId), exact: true }),
      client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.retryPlan(taskId), exact: true }),
      client.invalidateQueries({
        refetchType: 'active',
        predicate: query => query.meta?.governedOperationSurface === true,
      }),
    ];
    if (operation?.taskKind !== 'WorkerTask') {
      requests.push(client.invalidateQueries({
        queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.item(taskId),
        exact: true,
      }));
    }
    await Promise.all(requests);
  };
  const retryChildren = useMutation({
    mutationFn: (request: RetryExecutionQueueDescendantsRequest) => workerOperationsApi.retryDescendants(taskId, request),
    onSettled: refresh,
  });
  const retryRoot = useMutation({
    mutationFn: (reason: string) => workerOperationsApi.executeItemAction(taskId, 'retry', reason),
    onSettled: refresh,
  });
  const controlRoot = useMutation({
    mutationFn: ({ action, reason }: { action: 'pause' | 'resume' | 'cancel'; reason: string }) =>
      workerOperationsApi.executeItemAction(taskId, action, reason),
    onSettled: refresh,
  });
  return { root, model, plan, refresh, retryChildren, retryRoot, controlRoot, isModelChangeRequest };
}
