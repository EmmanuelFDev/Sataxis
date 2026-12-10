import { useQuery } from '@tanstack/react-query';
import { useRef } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationIdsRefreshQueryMeta, governedOperationItemRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_REALTIME_ENTITY_TYPES } from '@/shared/governed-operations/governedResourceState.types';
import type { EntityId } from '@/shared/entityId';
import { accessChangeTasksApi } from '../api/accessChangeTasksApi';
import { mapAccessChangeTask } from '../domain/accessChangeTask.mapper';
import type { AccessChangeTask } from '../domain/accessChangeTask.types';

const queries = DOMAIN_QUERIES.accessChangeTasks;

export function useAccessChangeTaskDetailQuery(id: EntityId | null, enabled: boolean = true, refetchInterval: number | false = false) {
  const query = useQuery<AccessChangeTask>({
    queryKey: queries.keys.item(id ?? ''),
    queryFn: async ({ signal }) => {
      const dto = await accessChangeTasksApi.getById(id!, signal);
      return mapAccessChangeTask(dto);
    },
    enabled: Boolean(id) && enabled,
    ...queries.item,
    staleTime: 0,
    refetchOnMount: 'always',
    refetchInterval: query => {
      if (refetchInterval !== false) return refetchInterval;
      const summary = query.state.data?.childSummary;
      const activeDescendants = (summary?.pending ?? 0) + (summary?.running ?? 0) + (summary?.paused ?? 0);
      return activeDescendants > 0 ? 2_000 : false;
    },
    refetchIntervalInBackground: false,
    meta: combineGovernedOperationQueryMeta(
      governedOperationItemRefreshQueryMeta<AccessChangeTask>('AccessChangeTask'),
      governedOperationIdsRefreshQueryMeta<AccessChangeTask>(GOVERNED_REALTIME_ENTITY_TYPES, task => [task.id]),
    ),
  });
  const freshRead = useRef({ id, ready: false });
  if (freshRead.current.id !== id) freshRead.current = { id, ready: false };
  if (query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching) freshRead.current.ready = true;

  const errorMessage = !freshRead.current.ready && (query.isError || query.isRefetchError)
    ? `No se pudo cargar el detalle del cambio de modelo. ${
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
