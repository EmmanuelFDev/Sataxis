import type { AccessRemediationCapability, AccessRemediationTask } from './accessRemediationTask.types';

export function evaluateRemediationCapabilities(task: Omit<AccessRemediationTask, 'capabilities' | 'operationLabel'>): AccessRemediationCapability {
  const activeQueue = ['Queued', 'Scheduled', 'Running', 'Retry', 'Paused'].includes(task.executionQueueStatus);
  const activeObservation = ['Queued', 'Scheduled', 'Running', 'Retry', 'Paused'].includes(
    task.observation?.status ?? ''
  );
  const eligibleQueueStatus = ['Approved', 'PendingExecution', 'Failed'].includes(task.status);
  const assignEligibleStatus = ['Created', 'PendingApproval', 'Approved'].includes(task.status);
  const rejectEligibleStatus = task.canDecideApproval === true && ['Created', 'PendingApproval'].includes(task.status);
  const reopenEligibleStatus = ['Rejected', 'Cancelled'].includes(task.status);
  const manualEligibleStatus = ['Approved', 'PendingExecution'].includes(task.status)
    || (task.status === 'Created' && task.requiredApprovalCount === 0);
  const exceptionEligibleStatus = ['Created', 'PendingApproval', 'Approved', 'Failed'].includes(task.status);
  const approvalsComplete = task.approvalCount >= task.requiredApprovalCount;
  const manualDispatch = !task.workerDispatch || task.workerDispatch.mode === 'Manual';
  const retryAutomaticDispatch = Boolean(task.workerDispatch?.canRetry);
  const dispatchEligible = task.status === 'Failed' || manualDispatch || retryAutomaticDispatch;

  const statusQueueBlockReason =
    task.executionQueueStatus === 'Running'
      ? 'La operación ya está en ejecución.'
      : task.executionQueueStatus === 'Queued'
      ? 'La operación ya se encuentra en cola.'
      : task.executionQueueStatus === 'Scheduled'
      ? 'La operación ya está programada.'
      : task.executionQueueStatus === 'Paused'
      ? 'La operación está pausada en el Worker.'
      : task.executionQueueStatus === 'Retry'
      ? 'La operación está esperando reintento en el Worker.'
      : task.status === 'Completed'
      ? 'La operación ya fue completada.'
      : task.status === 'Verified'
      ? 'La operación ya fue verificada.'
      : task.status === 'Closed'
      ? 'La operación está cerrada.'
      : task.status === 'Cancelled'
      ? 'La operación fue cancelada.'
      : task.status === 'Rejected'
      ? 'La operación fue rechazada.'
      : task.status === 'Created' || task.status === 'PendingApproval'
      ? 'La operación está pendiente de aprobación.'
      : undefined;

  const backendQueueBlockReason = task.queueBlockReason || task.retryBlockReason || undefined;
  const queueAllowed = task.isAutomatic
    && !activeQueue
    && eligibleQueueStatus
    && approvalsComplete
    && dispatchEligible
    && !backendQueueBlockReason;
  const queueBlockReason = !task.isAutomatic
    ? 'La operación requiere ejecución manual.'
    : statusQueueBlockReason
    ? statusQueueBlockReason
    : !approvalsComplete
    ? `Requiere ${task.requiredApprovalCount} aprobación(es); tiene ${task.approvalCount}.`
    : !dispatchEligible
    ? 'El modo de despacho o el estado actual bloquean el reenvío.'
    : backendQueueBlockReason;

  const canQueue = {
    allowed: queueAllowed,
    blockReason: queueBlockReason,
  };

  const bulkAllowed = queueAllowed && (!task.requiresJustification || Boolean(task.justification?.trim()));
  const canBulkSelect = {
    allowed: bulkAllowed,
    blockReason: !bulkAllowed
      ? (statusQueueBlockReason
          ? statusQueueBlockReason
          : queueBlockReason
          ? queueBlockReason
          : backendQueueBlockReason
          ? backendQueueBlockReason
          : task.requiresJustification && !task.justification?.trim()
          ? 'Requiere justificación para ser encolada.'
          : undefined)
      : undefined,
  };

  const canAssign = {
    allowed: assignEligibleStatus && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : !assignEligibleStatus
      ? 'Sólo pueden asignarse tareas solicitadas, pendientes de aprobación o aprobadas.'
      : undefined,
  };

  const canApprove = {
    allowed: task.canDecideApproval === true && ['Created', 'PendingApproval'].includes(task.status)
      && task.approvalCount < task.requiredApprovalCount
      && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : task.canDecideApproval !== true
      ? 'No estás habilitado para decidir el nivel activo de esta solicitud.'
      : !['Created', 'PendingApproval'].includes(task.status)
      ? 'La tarea no se encuentra en estado pendiente de aprobación.'
      : task.approvalCount >= task.requiredApprovalCount
      ? 'Ya cuenta con todas las aprobaciones requeridas.'
      : undefined,
  };

  const canReject = {
    allowed: rejectEligibleStatus && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : !rejectEligibleStatus
      ? 'Sólo los aprobadores habilitados pueden rechazar una solicitud pendiente.'
      : undefined,
  };

  const canRecalculate = {
    allowed: task.status === 'Created' && !activeQueue && !activeObservation
      && !task.executedAt && !task.verifiedAt
      && ['GovernedPermissionGrant', 'GovernedPermissionRevoke', 'GovernedRoleGrant', 'GovernedRoleRevoke'].includes(task.remediationType)
      && Boolean(task.technicalPermissionId || task.technicalRoleId),
    blockReason: 'Sólo pueden recalcularse operaciones técnicas solicitadas sin una ejecución activa.',
  };

  const canReopen = {
    allowed: reopenEligibleStatus && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : !reopenEligibleStatus
      ? 'Sólo pueden reabrirse tareas rechazadas o canceladas.'
      : undefined,
  };

  const canCompleteManual = {
    allowed: manualEligibleStatus && !task.isAutomatic && approvalsComplete && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : !manualEligibleStatus
      ? 'La ejecución manual requiere las aprobaciones exigidas y un estado habilitado.'
      : task.isAutomatic
      ? 'La tarea está configurada para ejecución automática mediante el Worker.'
      : !approvalsComplete
      ? `Requiere ${task.requiredApprovalCount} aprobación(es); tiene ${task.approvalCount}.`
      : undefined,
  };

  const hasExceptionSource = Boolean(task.certificationItemId || task.accessDeviationId);
  const canRegisterException = {
    allowed: exceptionEligibleStatus && hasExceptionSource && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : !exceptionEligibleStatus
      ? 'La excepción sólo puede solicitarse antes de ejecutar la tarea o después de una falla.'
      : !hasExceptionSource
      ? 'Sólo pueden registrarse excepciones originadas por una certificación o desvío.'
      : undefined,
  };

  const canVerify = {
    allowed: task.status === 'VerificationPending' && !activeQueue,
    blockReason: activeQueue
      ? statusQueueBlockReason
      : task.status !== 'VerificationPending'
      ? 'Sólo pueden verificarse operaciones pendientes de verificación.'
      : undefined,
  };

  const canObserve = {
    allowed: Boolean(task.canObserve) && !activeQueue && !activeObservation,
    blockReason: !task.canObserve
      ? 'La observación no está disponible para esta tarea.'
      : activeQueue
      ? statusQueueBlockReason
      : activeObservation
      ? 'La tarea ya tiene una observación activa en el Worker.'
      : undefined,
  };

  const local: AccessRemediationCapability = {
    canAssign,
    canApprove,
    canReject,
    canReopen,
    canRecalculate,
    canCompleteManual,
    canRegisterException,
    canVerify,
    canObserve,
    canRecoverSap: {
      allowed: task.status === 'Failed' && !task.isDryRunOnly && Boolean(task.sapRecovery)
        && !task.sapRecovery?.resolvedAt && !activeQueue && !activeObservation,
    },
    canQueue,
    canBulkSelect,
  };
  const action = (key: keyof AccessRemediationCapability) => {
    const authority = task.actionCapabilities?.[key];
    const localAction = local[key];
    const allowed = authority?.allowed === true && localAction.allowed && !activeObservation;
    return {
      allowed,
      blockReason: activeObservation ? 'La tarea tiene una observaci\u00f3n activa en el Worker.'
        : authority?.allowed === false ? authority.blockReason
        : !authority ? 'Actualice la tarea para consultar sus acciones disponibles.'
        : localAction.blockReason,
    };
  };
  return {
    canAssign: action('canAssign'),
    canApprove: action('canApprove'),
    canReject: action('canReject'),
    canReopen: action('canReopen'),
    canRecalculate: action('canRecalculate'),
    canCompleteManual: action('canCompleteManual'),
    canRegisterException: action('canRegisterException'),
    canVerify: action('canVerify'),
    canObserve: action('canObserve'),
    canRecoverSap: action('canRecoverSap'),
    canQueue: action('canQueue'),
    canBulkSelect: action('canBulkSelect'),
  };
}
