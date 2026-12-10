import { useQuery } from '@tanstack/react-query';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { combineGovernedOperationQueryMeta, governedOperationDependencyRefreshQueryMeta, governedOperationPagedRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { GOVERNED_REALTIME_ENTITY_TYPES } from '@/shared/governed-operations/governedResourceState.types';
import {
  accessRemediationTasksApi,
  type ListAccessRemediationTasksParams,
} from '../api/accessRemediationTasksApi';
import { mapAccessRemediationPage } from '../domain/accessRemediationTask.mapper';
import type { AccessRemediationPage, AccessRemediationTask } from '../domain/accessRemediationTask.types';

const queries = DOMAIN_QUERIES.accessRemediationTasks;

export function useAccessRemediationTasksQuery(params: ListAccessRemediationTasksParams = {}, options: { enabled?: boolean } = {}) {
  const query = useQuery<AccessRemediationPage>({
    enabled: options.enabled ?? true,
    queryKey: [
      ...queries.keys.table,
      params.page ?? 1,
      params.pageSize ?? 20,
      params.search ?? '',
      params.status ?? '',
      params.remediationType ?? '',
      params.personId ?? '',
      params.sortBy ?? '',
      params.sortDir ?? '',
    ],
    queryFn: async ({ signal }) => {
      const dto = await accessRemediationTasksApi.list(params, signal);
      return mapAccessRemediationPage(dto);
    },
    ...queries.table,
    meta: combineGovernedOperationQueryMeta(
      governedOperationPagedRefreshQueryMeta<AccessRemediationTask, AccessRemediationPage>('AccessRemediationTask'),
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
      persons: 0,
      pending: 0,
      approved: 0,
      scheduled: 0,
      failed: 0,
      verified: 0,
    },
  };
}
