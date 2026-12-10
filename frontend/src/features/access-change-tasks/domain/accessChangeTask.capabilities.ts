import type { AccessChangeTask } from './accessChangeTask.types';
import { resolveModelChangeLifecycleStatus } from './accessChangeTask.presentation';
import { approvalDecisionAvailability } from '@/shared/governed-operations/approvalFlow';

export interface ActionCapability {
  allowed: boolean;
  blockReason?: string;
}

export interface ModelTaskCapabilities {
  canApprove: ActionCapability;
  canReject: ActionCapability;
  canSchedule: ActionCapability;
  canApply: ActionCapability;
  canRevert: ActionCapability;
  canRetryDispatch: ActionCapability;
  canExtendExpiration: ActionCapability;
  canAcknowledgeExpiration: ActionCapability;
  canBulkSelect: ActionCapability;
}

export function canRetryLocalBatch(task: AccessChangeTask) {
  return task.executor === 'Api' && task.applicationStatus === 'Failed'
    && Boolean(task.applicationRowVersion) && task.decisionCapability.canRetryDispatch === true;
}

export function evaluateModelTaskCapabilities(
  task: AccessChangeTask,
  currentSysUserCanApprove: boolean = false
): ModelTaskCapabilities {
  const backendCap = task.decisionCapability;
  const approvalDecision = approvalDecisionAvailability(task.approvalRequirements ?? [], {
    canApprove: backendCap.canApprove,
    canReject: backendCap.canReject,
    blockReason: backendCap.blockReason || undefined,
  });
  const lifecycleStatus = resolveModelChangeLifecycleStatus(task);
  const isPendingApproval = lifecycleStatus === 'PendingApproval';
  const allowsManualExecution = lifecycleStatus === 'PendingExecution' || lifecycleStatus === 'Scheduled';
  // Validación específica por estado
  const statusBlockReason =
    task.status === 'Completed'
      ? 'La tarea ya fue completada.'
      : task.status === 'Running'
      ? 'La tarea ya está en ejecución.'
      : task.status === 'Cancelled'
      ? 'La tarea fue cancelada.'
      : task.status === 'Rejected'
      ? 'La tarea fue rechazada.'
      : undefined;

  // Aprobación
  const approveAllowed = approvalDecision.canApprove && currentSysUserCanApprove && isPendingApproval;
  const canApprove: ActionCapability = {
    allowed: approveAllowed,
    blockReason: !currentSysUserCanApprove
      ? 'No tiene permiso para aprobar esta tarea.'
      : !isPendingApproval
      ? 'La tarea no está pendiente de aprobación.'
      : approvalDecision.blockReason,
  };

  // Rechazo
  const rejectAllowed = approvalDecision.canReject && currentSysUserCanApprove && isPendingApproval;
  const canReject: ActionCapability = {
    allowed: rejectAllowed,
    blockReason: !currentSysUserCanApprove
      ? 'No tiene permiso para rechazar esta tarea.'
      : !isPendingApproval
      ? 'La tarea no está pendiente de aprobación.'
      : approvalDecision.blockReason,
  };

  // Programar
  const canScheduleAllowed = backendCap.canSchedule && !statusBlockReason && allowsManualExecution;
  const canSchedule: ActionCapability = {
    allowed: canScheduleAllowed,
    blockReason: statusBlockReason
      || backendCap.scheduleBlockReason
      || (!allowsManualExecution ? 'La tarea no admite programación en su estado actual.' : undefined),
  };

  // Aplicar inmediatamente
  const canApplyAllowed = backendCap.canApply && !statusBlockReason && allowsManualExecution;
  const canApply: ActionCapability = {
    allowed: canApplyAllowed,
    blockReason: statusBlockReason
      || backendCap.applyBlockReason
      || (!allowsManualExecution ? 'La tarea no admite aplicación manual en su estado actual.' : undefined),
  };

  // Revertir
  const canRevertAllowed = backendCap.canRevert && task.status !== 'Running';
  const revertBlockReason =
    task.status === 'Running'
      ? 'La tarea ya está en ejecución y no puede revertirse en este momento.'
      : task.status === 'Completed'
      ? 'La tarea ya fue completada.'
      : task.status === 'Cancelled'
      ? 'La propuesta ya fue cancelada.'
      : task.status === 'Rejected'
      ? 'La propuesta ya fue rechazada.'
      : backendCap.revertBlockReason || undefined;

  const canRevert: ActionCapability = {
    allowed: canRevertAllowed,
    blockReason: canRevertAllowed ? undefined : revertBlockReason,
  };

  // Reintentar despacho
  const canRetryDispatch: ActionCapability = {
    allowed: backendCap.canRetryDispatch,
    blockReason: backendCap.retryDispatchBlockReason || undefined,
  };

  // Vencimientos Agile: Prorrogar
  const extendForbidden = ['Queued', 'Running', 'Completed', 'Cancelled', 'Rejected'].includes(task.status);
  const canExtendExpiration: ActionCapability = {
    allowed: backendCap.canExtendAgileExpiration === true && task.isAgileExpiration && !extendForbidden,
    blockReason: backendCap.extendExpirationBlockReason || (!task.isAgileExpiration
      ? 'No es una tarea de vencimiento Agile.'
      : task.status === 'Completed'
      ? 'La tarea ya fue completada.'
      : task.status === 'Running'
      ? 'La tarea ya está en ejecución.'
      : task.status === 'Cancelled'
      ? 'La tarea fue cancelada.'
      : task.status === 'Rejected'
      ? 'La tarea fue rechazada.'
      : task.status === 'Queued'
      ? 'La tarea ya se encuentra en cola.'
      : undefined),
  };

  // Vencimientos Agile: Confirmar / Reconocer
  const canAcknowledgeExpiration: ActionCapability = {
    allowed: backendCap.canAcknowledgeAgileExpiration === true && task.isAgileExpiration && task.status === 'Completed' && task.requiresAcknowledgement && !task.isAcknowledged,
    blockReason: backendCap.acknowledgeExpirationBlockReason || (!task.isAgileExpiration
      ? 'No es una tarea de vencimiento Agile.'
      : task.status !== 'Completed'
      ? 'Sólo se puede confirmar una vez completada.'
      : !task.requiresAcknowledgement
      ? 'No requiere confirmación.'
      : task.isAcknowledged
      ? 'Ya fue confirmada.'
      : undefined),
  };

  const bulkAllowed = canSchedule.allowed || canApply.allowed || canRetryLocalBatch(task);
  const canBulkSelect: ActionCapability = {
    allowed: bulkAllowed,
    blockReason: !bulkAllowed
      ? (statusBlockReason || canSchedule.blockReason || canApply.blockReason || 'La tarea no admite programación ni aplicación en su estado actual.')
      : undefined,
  };

  return {
    canApprove,
    canReject,
    canSchedule,
    canApply,
    canRevert,
    canRetryDispatch,
    canExtendExpiration,
    canAcknowledgeExpiration,
    canBulkSelect,
  };
}
