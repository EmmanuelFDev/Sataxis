import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { EntityId } from '@/shared/entityId';
import { runNowScheduledJob } from '../api/scheduledJobsRepository';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';

export interface UseRunScheduledJobOptions {
  onRunSuccess?: (jobId: EntityId) => void;
}

export function useRunScheduledJob(options?: UseRunScheduledJobOptions) {
  const queryClient = useQueryClient();
  const { notifySuccess, notifyError } = useToastNotification();
  const policy = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'RunManually' });

  const mutation = useMutation({
    mutationFn: ({ id, operationReason }: { id: EntityId; operationReason: string }) => runNowScheduledJob(id, operationReason),
    onSuccess: async (response, { id }) => {
      notifySuccess(response.resultMessage);
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.table,
      });
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.queue,
      });
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.scheduledJobs.keys.domain });
      await queryClient.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain });
      options?.onRunSuccess?.(id);
    },
    onError: (err: unknown) => {
      notifyError(
        err instanceof Error ? err.message : 'No se pudo ejecutar el proceso programado.',
      );
    },
  });

  const runNowAsync = async (id: EntityId) => {
    if (!policy.isReady || !policy.operationReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      message: '¿Querés ejecutar ahora este proceso programado?',
      confirmLabel: 'Ejecutar', cancelLabel: 'Volver',
    });
    if (operationReason === null) return;
    return mutation.mutateAsync({ id, operationReason });
  };

  return {
    runNow: (id: EntityId) => { void runNowAsync(id); },
    runNowAsync,
    isPending: mutation.isPending,
    error: mutation.error instanceof Error ? mutation.error.message : '',
  };
}
