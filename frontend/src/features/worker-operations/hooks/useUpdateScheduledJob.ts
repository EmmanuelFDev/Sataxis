import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { updateScheduledJob, type ScheduledJobConfiguration } from '../api/scheduledJobUpdate';
import type { ScheduledJob } from '../domain/scheduledJob.types';

export interface UpdateScheduledJobParams {
  original: ScheduledJob;
  changes: Partial<ScheduledJobConfiguration>;
  operationReason: string;
}

export function useUpdateScheduledJob() {
  const queryClient = useQueryClient();
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();

  const mutation = useMutation({
    mutationFn: ({ original, changes, operationReason }: UpdateScheduledJobParams) =>
      updateScheduledJob(original, changes, operationReason),
    onSuccess: (updated: ScheduledJob, { original, changes }: UpdateScheduledJobParams) => {
      const meta = extractGovernedResultMetadata(updated, String(original.id));
      trackOperation({
        kind: 'scheduledJob',
        action: 'update',
        entityId: String(original.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: String(changes.name || updated.name || original.name).trim(),
      });
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.item(updated.id),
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
        err instanceof Error ? err.message : 'No se pudo actualizar el proceso programado.',
      );
    },
  });

  return {
    update: mutation.mutate,
    updateAsync: mutation.mutateAsync,
    isPending: mutation.isPending,
    error: mutation.error instanceof Error ? mutation.error.message : '',
    reset: mutation.reset,
  };
}
