import { useMutation, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import type { EntityId } from '@/shared/entityId';
import { toggleScheduledJob } from '../api/scheduledJobsRepository';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';

export interface ToggleScheduledJobParams {
  id: EntityId;
  name: string;
  enable: boolean;
  operationReason: string;
}

export function useToggleScheduledJob() {
  const queryClient = useQueryClient();
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const activation = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Activate' });
  const deactivation = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Deactivate' });

  const mutation = useMutation({
    mutationFn: ({ id, enable, operationReason }: ToggleScheduledJobParams) => toggleScheduledJob(id, enable, operationReason),
    onSuccess: async (result, { id, name, enable }) => {
      const meta = extractGovernedResultMetadata(result, String(id));
      trackOperation({
        kind: 'scheduledJob',
        action: enable ? 'activate' : 'deactivate',
        entityId: String(id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: name,
      });
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.domain,
      });
    },
    onError: (err: unknown) => {
      notifyError(
        err instanceof Error ? err.message : 'No se pudo cambiar el estado del proceso.',
      );
    },
  });

  const toggleAsync = async (request: Omit<ToggleScheduledJobParams, 'operationReason'>) => {
    const policy = request.enable ? activation : deactivation;
    if (!policy.isReady || !policy.operationReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: policy.operationReasonMode, requiredByApproval: policy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      message: `¿Querés ${request.enable ? 'activar' : 'desactivar'} el proceso «${request.name}»?`,
      confirmLabel: request.enable ? 'Activar' : 'Desactivar', cancelLabel: 'Volver',
    });
    if (operationReason === null) return;
    return mutation.mutateAsync({ ...request, operationReason });
  };

  return {
    toggle: (request: Omit<ToggleScheduledJobParams, 'operationReason'>) => { void toggleAsync(request); },
    toggleAsync,
    isPending: mutation.isPending,
    error: mutation.error instanceof Error ? mutation.error.message : '',
  };
}
