import { useQuery } from '@tanstack/react-query';
import { useRef } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationIdsRefreshQueryMeta, governedOperationItemRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_REALTIME_ENTITY_TYPES } from '@/shared/governed-operations/governedResourceState.types';
import type { EntityId } from '@/shared/entityId';
import { accessRemediationTasksApi } from '../api/accessRemediationTasksApi';
import { mapAccessRemediationTask } from '../domain/accessRemediationTask.mapper';
import type { AccessRemediationTask } from '../domain/accessRemediationTask.types';

const queries = DOMAIN_QUERIES.accessRemediationTasks;

export function useAccessRemediationTaskDetailQuery(id: EntityId | null, enabled: boolean = true) {
  const query = useQuery<AccessRemediationTask>({
    queryKey: queries.keys.item(id ?? ''),
    queryFn: async ({ signal }) => {
      const dto = await accessRemediationTasksApi.getById(id!, signal);
      return mapAccessRemediationTask(dto);
    },
    enabled: Boolean(id) && enabled,
    ...queries.item,
    staleTime: 0,
    refetchOnMount: 'always',
    meta: combineGovernedOperationQueryMeta(
      governedOperationItemRefreshQueryMeta<AccessRemediationTask>('AccessRemediationTask'),
      governedOperationIdsRefreshQueryMeta<AccessRemediationTask>(GOVERNED_REALTIME_ENTITY_TYPES, task =>
        [task.id, task.executionQueueItemId, task.observation?.executionQueueItemId].filter((id): id is string => Boolean(id))),
    ),
  });
  const freshRead = useRef({ id, ready: false });
  if (freshRead.current.id !== id) freshRead.current = { id, ready: false };
  if (query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching) freshRead.current.ready = true;

  const errorMessage = !freshRead.current.ready && (query.isError || query.isRefetchError)
    ? `No se pudo cargar el detalle de la operación de acceso. ${
        query.error instanceof Error ? query.error.message : ''
      }`
    : '';

  return {
    ...query,
    data: freshRead.current.ready ? query.data : undefined,
    task: freshRead.current.ready ? query.data ?? null : null,
    isLoading: !freshRead.current.ready && (query.isLoading || query.isFetching),
    errorMessage,
  };
}
