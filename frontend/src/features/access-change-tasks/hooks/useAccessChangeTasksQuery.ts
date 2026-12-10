import { useQuery } from '@tanstack/react-query';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta, governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_REALTIME_ENTITY_TYPES } from '@/shared/governed-operations/governedResourceState.types';
import { accessChangeTasksApi, type ListAccessChangeTasksParams } from '../api/accessChangeTasksApi';
import { mapAccessChangeOperationalPage } from '../domain/accessChangeTask.mapper';
import type { AccessChangeOperationalPage, AccessChangeTask } from '../domain/accessChangeTask.types';

const queries = DOMAIN_QUERIES.accessChangeTasks;

export function useAccessChangeTasksQuery(params: ListAccessChangeTasksParams = {}, options: { enabled?: boolean } = {}) {
  const query = useQuery<AccessChangeOperationalPage>({
    enabled: options.enabled ?? true,
    queryKey: [
      ...queries.keys.table,
      params.page ?? 1,
      params.pageSize ?? 20,
      params.search ?? '',
      params.status ?? '',
      params.entityType ?? '',
      params.sortBy ?? '',
      params.sortDir ?? '',
    ],
    queryFn: async ({ signal }) => {
      const dto = await accessChangeTasksApi.list(params, signal);
      return mapAccessChangeOperationalPage(dto);
    },
    ...queries.table,
    meta: combineGovernedOperationQueryMeta(
      governedOperationPagedRefreshQueryMeta<AccessChangeTask, AccessChangeOperationalPage>('AccessChangeTask'),
      governedOperationDependencyRefreshQueryMeta(...GOVERNED_REALTIME_ENTITY_TYPES),
    ),
    refetchOnMount: query => governedOperationRefetchOnMount(query.state.data?.items.flatMap(task => task.pendingOperations ?? [])),
    refetchInterval: query => governedOperationFallbackInterval(query.state.data?.items.flatMap(task => task.pendingOperations ?? [])),
    refetchIntervalInBackground: false,
  });

  return {
    ...query,
    pageData: query.data,
    tasks: query.data?.items ?? [],
    total: query.data?.total ?? 0,
    page: query.data?.page ?? params.page ?? 1,
    pageSize: query.data?.pageSize ?? params.pageSize ?? 20,
    totals: query.data?.totals ?? {
      total: 0,
      initialScopeImpacts: 0,
      pendingApproval: 0,
      approvedReady: 0,
      runningOrFailed: 0,
    },
  };
}
