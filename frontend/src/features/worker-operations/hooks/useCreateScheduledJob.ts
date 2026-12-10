import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { createScheduledJob } from '../api/scheduledJobsRepository';
import type { ScheduledJob, ScheduledJobCreateRequest } from '../domain/scheduledJob.types';

export function useCreateScheduledJob() {
  const queryClient = useQueryClient();
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();

  const mutation = useMutation({
    mutationFn: (payload: ScheduledJobCreateRequest) => createScheduledJob(payload),
    onSuccess: (created: ScheduledJob, payload: ScheduledJobCreateRequest) => {
      const meta = extractGovernedResultMetadata(created);
      trackOperation({
        kind: 'scheduledJob',
        action: 'create',
        entityId: String(created.id ?? meta.entityId ?? ''),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: (created.name || payload.name).trim(),
      });
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.table,
      });
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.queue,
      });
    },
    onError: (err: unknown) => {
      notifyError(
        err instanceof Error ? err.message : 'No se pudo crear el proceso programado.',
      );
    },
  });

  return {
    create: mutation.mutate,
    createAsync: mutation.mutateAsync,
    isPending: mutation.isPending,
    error: mutation.error instanceof Error ? mutation.error.message : '',
    reset: mutation.reset,
  };
}
