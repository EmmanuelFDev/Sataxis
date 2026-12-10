import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useGovernedOperationToast } from '@/shared/governed-operations/GovernedOperationToastProvider';
import { getAccessApprovalPolicy } from '@/features/access-approval-policy/api/accessApprovalPolicyRepository';
import { deleteScheduledJob } from '../api/scheduledJobsRepository';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';

export function useDeleteScheduledJob() {
  const queryClient = useQueryClient();
  const { runTrackedOperation } = useGovernedOperationToast();
  const reasonPolicy = useActionExecutionPolicy({ entityType: 'ScheduledJob', operationType: 'Delete' });

  const actionPolicy = useQuery({
    queryKey: ['access-change-approval-policy'],
    queryFn: ({ signal }) => getAccessApprovalPolicy(signal),
    staleTime: 60_000,
  });

  const deletePolicy = actionPolicy.data?.actionPolicies.find(
    item => item.entityType === 'ScheduledJob' && item.operationType === 'Delete',
  );
  const deleteMode = deletePolicy?.mode ?? 'Governed';
  const deleteApprovalCount = deletePolicy?.requiredApprovalCount ?? 0;
  const deleteRequiresApproval = deleteMode === 'Governed' && deleteApprovalCount > 0;

  const mutation = useMutation({
    mutationFn: ({ job, operationReason }: { job: ScheduledJob; operationReason: string }) =>
      deleteScheduledJob(job.id, operationReason.trim() || null),
    onSuccess: async () => {
      await queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.scheduledJobs.keys.domain,
      });
    },
  });

  const executeDelete = async (job: ScheduledJob) => {
    const name = job.name || job.code || 'seleccionado';
    const mode = deleteMode === 'Immediate' ? 'Immediate' : 'Governed';
    if (!reasonPolicy.isReady || !reasonPolicy.operationReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: reasonPolicy.operationReasonMode,
      requiredByApproval: reasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: 'Eliminar proceso programado',
      message: deleteRequiresApproval
        ? `Se solicitará eliminar el proceso programado ${name}. Requiere ${deleteApprovalCount} aprobación(es) y seguirá vigente hasta que el Worker ejecute la tarea.`
        : mode === 'Governed' ? `Se solicitará eliminar el proceso programado ${name} sin aprobación. Seguirá vigente hasta que el Worker ejecute la tarea.`
        : `Se eliminará lógicamente el proceso programado ${name} de forma inmediata. Su historial de ejecuciones se conservará.`,
      confirmLabel: 'Eliminar',
      cancelLabel: 'Volver',
    });

    if (operationReason === null) return;

    try {
      await runTrackedOperation(
        mutation.mutateAsync({ job, operationReason }),
        {
          kind: 'scheduledJob',
          action: 'delete',
          entityId: String(job.id),
          itemLabel: name,
          errorTitle: 'No se pudo eliminar el proceso programado',
        },
      );
    } catch {
      // El error ya es gestionado por la promesa y notificación
    }
  };

  return {
    deleteProcess: executeDelete,
    isPending: mutation.isPending,
    error: mutation.error instanceof Error ? mutation.error.message : '',
  };
}
