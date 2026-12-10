import type { GovernedOperationSummary } from './governedOperationSchema';
import type { AccessChangeSnapshot, ModelChangeApplication, WorkerDispatchDecision } from '@/features/access-change-tasks/domain/accessChangeTask.types';

export interface GovernedModelTaskResult extends ModelChangeApplication {
  id?: string;
  snapshot?: Pick<AccessChangeSnapshot, 'status'> | null;
  workerDispatch?: Pick<WorkerDispatchDecision, 'status'> | null;
}

export function governedModelTaskFeedback(task: GovernedModelTaskResult): string {
  if (task.executor === 'Api') {
    switch (task.applicationStatus) {
      case 'Applied': return 'El cambio se aplicó correctamente.';
      case 'Accepted': return 'La solicitud quedó registrada. Falta confirmar si se aplicó el cambio.';
      case 'PendingReason': return 'Falta registrar el motivo del cambio.';
      case 'Failed': return task.approvalStatus === 'Approved'
        ? 'Aprobación registrada. El cambio no se aplicó. Revise la ficha en Tareas de cambios.'
        : 'El cambio no se aplicó. Revise la ficha en Tareas de cambios.';
      case 'Rejected': return 'La propuesta fue rechazada.';
      case 'Withdrawn': return 'La propuesta fue retirada.';
      default: return modelChangeStatusFeedback(task.applicationStatus ?? task.snapshot?.status);
    }
  }
  return modelChangeStatusFeedback(task.workerDispatch?.status ?? task.snapshot?.status);
}

export function governedModelChangeFeedback(
  operations: readonly GovernedOperationSummary[],
  taskId: string | null | undefined,
  appliedMessage: string,
): string {
  if (!taskId) return appliedMessage;
  const operation = operations.find(item => item.taskId === taskId);
  if (operation?.applied) return 'El cambio del modelo se aplicó correctamente.';
  const status = operation?.workerDispatch?.status ?? operation?.presentationState;
  return modelChangeStatusFeedback(status);
}

export function modelChangeStatusFeedback(status: string | null | undefined): string {
  switch (status) {
    case 'WaitingApproval':
    case 'PendingApproval':
      return 'Se solicitó la aprobación para realizar el cambio.';
    case 'WaitingManual':
      return 'El cambio está aprobado y espera el envío manual al Worker.';
    case 'Queued':
    case 'Dispatched':
      return 'El cambio fue enviado al Worker.';
    case 'Scheduled':
      return 'El cambio quedó programado para su ejecución.';
    case 'Running':
      return 'El Worker está aplicando el cambio.';
    case 'Blocked':
    case 'DispatchFailed':
      return 'El cambio se registró, pero su envío al Worker está bloqueado. Revise la tarea en Gobierno de cambios.';
    default:
      return 'El cambio se registró. Puede consultar su estado en Gobierno de cambios.';
  }
}
