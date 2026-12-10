import { governedOperationRefreshQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import { governedOperationFallbackInterval, governedOperationRefetchOnMount } from '@/shared/governed-operations/governedOperationFallback';
import { useQuery } from '@tanstack/react-query';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import { mapAccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.mapper';
import type { AccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.types';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { AccessDeviation } from '../domain/accessDeviationTypes';

export function useAccessDeviationTask(deviation: AccessDeviation) {
  return useQuery({
    ...DOMAIN_QUERIES.accessRemediationTasks.item,
    queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.deviationContext(deviation.id),
    queryFn: async ({ signal }) => {
      const context = await accessRemediationTasksApi.byDeviation(deviation.id, signal);
      return { task: context.task ? mapAccessRemediationTask(context.task) : null,
        governedOperations: context.governedOperations ?? [], governedTask: context.governedTask, canStartNewDecision: context.canStartNewDecision };
    },
    enabled: !deviation.isDeleted,
    meta: governedOperationRefreshQueryMeta<
      { task: AccessRemediationTask | null },
      AccessRemediationTask
    >(
      ['AccessRemediationTask'],
      data => data.task ? [data.task] : [],
      'item',
    ),
    refetchOnMount: query => governedOperationRefetchOnMount(query.state.data?.governedOperations),
    refetchInterval: query => governedOperationFallbackInterval(query.state.data?.governedOperations)
      || (deviation.status === 'PendingRemediation' ? 5000 : false),
    refetchIntervalInBackground: false,
  });
}
