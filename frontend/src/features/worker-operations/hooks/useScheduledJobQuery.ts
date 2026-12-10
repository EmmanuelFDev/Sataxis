import { useQuery } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationItemQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import {
  governedOperationFallbackInterval,
} from '@/shared/governed-operations/governedOperationFallback';
import { hasActiveGovernedEntityWork, visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { deletionPendingOf } from '@/utils/display';
import { fetchScheduledJobById } from '../api/scheduledJobsRepository';
import type { ScheduledJob } from '../domain/scheduledJob.types';

export function useScheduledJobQuery(id: EntityId | null | undefined) {
  const query = useQuery({
    ...DOMAIN_QUERIES.scheduledJobs.item,
    queryKey: DOMAIN_QUERIES.scheduledJobs.keys.item(id ?? ('' as EntityId)),
    queryFn: ({ signal }) => {
      if (!id) throw new Error('Identificador no válido.');
      return fetchScheduledJobById(id, signal);
    },
    enabled: Boolean(id),
    staleTime: 0,
    meta: governedOperationItemQueryMeta<ScheduledJob>('ScheduledJob'),
    refetchOnMount: 'always',
    refetchInterval: currentQuery =>
      governedOperationFallbackInterval(visibleEntityOperations(currentQuery.state.data)),
    refetchIntervalInBackground: false,
  });

  const job = query.data ?? null;
  const isLocked = Boolean(
    job && (hasActiveGovernedEntityWork(job) || deletionPendingOf(job)),
  );
  const governedOperation = job?.governedOperations?.[0];

  return {
    query,
    job,
    isLocked,
    governedOperation,
    isLoading: query.isLoading,
    isFetching: query.isFetching,
    error: query.error instanceof Error ? query.error.message : '',
    refetch: query.refetch,
  };
}
