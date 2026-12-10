import { useMutation, useQueryClient } from '@tanstack/react-query';
import { accessRemediationTasksApi, type CreateAccessRemediationRequest } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import { mapAccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.mapper';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import { notifySuccess } from '@/shared/hooks/useToastNotification';
import type { AccessDeviation } from '../domain/accessDeviationTypes';

export function createDeviationRemediationRequest(deviation: AccessDeviation, justification = ''): CreateAccessRemediationRequest {
  const grant = deviation.deviationType === 'MissingRequiredAccess';
  return {
    accessDeviationId: deviation.id,
    certificationCampaignId: deviation.certificationCampaignId,
    certificationItemId: deviation.certificationItemId,
    remediationType: grant
      ? (deviation.technicalRoleId ? 'GrantTechnicalRole' : 'GrantTechnicalPermission')
      : (deviation.technicalRoleId ? 'RevokeTechnicalRole' : 'RevokeTechnicalPermission'),
    recommendedAction: `${grant ? 'Asignar' : 'Revocar'} ${deviation.technicalRoleId ? 'Rol' : 'Permiso'} Técnico directo`,
    isAutomatic: true,
    justification: justification.trim(),
  };
}

export function useAccessDeviationRemediation(deviation: AccessDeviation) {
  const client = useQueryClient();
  const grant = deviation.deviationType === 'MissingRequiredAccess';
  const operation = grant ? 'asignación' : 'revocación';
  const verb = grant ? 'asignar' : 'revocar';
  return useMutation({
    mutationFn: (justification: string) => accessRemediationTasksApi.create(createDeviationRemediationRequest(deviation, justification)),
    onSuccess: async ({ id, governedTask, message: receiptMessage }) => {
      // El alta ya fue aceptada. Un fallo al consultar el estado o refrescar la caché
      // no debe presentar el formulario como fallido ni invitar a repetir la escritura.
      let message = governedTask ? governedModelTaskFeedback(governedTask) : receiptMessage || `Se registró la ${operation}. Consulte el estado de la tarea.`;
      try {
        if (!id) throw new Error("La remediación espera la autorización general.");
        const task = mapAccessRemediationTask(await accessRemediationTasksApi.getById(id));
        client.setQueryData(DOMAIN_QUERIES.accessRemediationTasks.keys.item(id), task);
        if (task.status === 'PendingApproval') {
          message = `Se solicitó la aprobación para ${verb} el acceso.`;
        } else if (task.status === 'Verified') {
          message = `La tarea de ${operation} ya está verificada.`;
        } else if (['Queued', 'Scheduled', 'Running', 'Retry'].includes(task.executionQueueStatus)) {
          message = `La ${operation} fue enviada al Worker.`;
        } else if (task.workerDispatch?.mode === 'Manual' && task.status === 'PendingExecution') {
          message = `Se registró la ${operation} y quedó pendiente de envío manual al Worker.`;
        }
      } catch {
        // La tarea aceptada sigue disponible por su identificador.
      }
      notifySuccess(message);
      void Promise.allSettled([
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessRemediationTasks.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessChangeTasks.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.accessDeviations.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.domain }),
        client.invalidateQueries({ queryKey: DOMAIN_QUERIES.certificationCampaigns.keys.domain }),
      ]);
    },
  });
}
