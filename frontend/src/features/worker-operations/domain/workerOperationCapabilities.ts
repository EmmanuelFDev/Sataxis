import type { WorkerJobItem, WorkerOperationCapabilities } from './workerOperation.types';

export function getWorkerItemCapabilities(item: WorkerJobItem): WorkerOperationCapabilities {
  const externalPrerequisite = ['ExternalIdentityPending', 'ExternalObservationPending'].includes(item.waitingReasonCode || '');
  const isLegacyExternalPause = item.status === 'Paused' && externalPrerequisite;

  const isGovernedCampaign = item.jobType === 'CertificationCampaign.Execute'
    && ['Queued', 'Scheduled', 'Retry', 'Paused'].includes(item.status);

  const isPaused = item.status === 'Paused';

  // Pausar: permitido para estados activos/programados que no tengan pausa solicitada
  const canPause = ['Running', 'Scheduled', 'Queued', 'Retry'].includes(item.status) && !item.pauseRequested;

  // También permite retirar explícitamente una orden de pausa que quedó en un trabajo pendiente.
  const pendingPause = item.pauseRequested && ['Queued', 'Scheduled', 'Retry'].includes(item.status);
  const canResume = ((isPaused && item.pauseRequested) || pendingPause) && !externalPrerequisite;

  // Reintentar: admitido para fallos o pausas legacy externas, siempre que no haya motivo de bloqueo
  const canRetryBase = isLegacyExternalPause || item.status === 'Failed';
  const canRetry = canRetryBase && !item.retryBlockReason;

  // La API conserva de forma atómica el estado de las certificaciones pendientes.
  const cancelCandidate = ['Queued', 'Scheduled', 'Running', 'Paused', 'Retry', 'Failed'].includes(item.status);
  const cancelBlockReason = item.cancelBlockReason || null;
  const canCancel = cancelCandidate && !cancelBlockReason;

  // Consultar sin modificar: exclusivamente para ejecuciones de remediación de acceso fallidas
  const canObserve = item.status === 'Failed'
    && item.jobType === 'AccessRemediationExecution'
    && !item.observeBlockReason;

  return {
    canPause: canPause && !item.cancelRequested && item.actionCapabilities?.canPause?.allowed === true,
    canResume: canResume && !item.cancelRequested && item.actionCapabilities?.canResume?.allowed === true,
    canRetry: canRetry && !item.cancelRequested && item.actionCapabilities?.canRetry?.allowed === true,
    canCancel: canCancel && !item.cancelRequested && item.actionCapabilities?.canCancel?.allowed === true,
    canObserve: canObserve && item.actionCapabilities?.canObserve?.allowed === true,
    isPaused,
    isLegacyExternalPause,
    isGovernedCampaign,
    pauseBlockReason: item.pauseReason || null,
    retryBlockReason: item.actionCapabilities?.canRetry?.blockReason || item.retryBlockReason || null,
    cancelBlockReason: item.actionCapabilities?.canCancel?.blockReason || cancelBlockReason,
    observeBlockReason: item.actionCapabilities?.canObserve?.blockReason || item.observeBlockReason || null,
  };
}

export interface WorkerBulkSelectionCapability {
  allowed: boolean;
  blockReason?: string;
}

/**
 * Una fila puede participar de una selección masiva cuando conserva al menos
 * una acción operativa. Las acciones concretas se resuelven luego por
 * intersección estricta para toda la selección.
 */
export function getWorkerBulkSelectionCapability(item: WorkerJobItem): WorkerBulkSelectionCapability {
  const capabilities = getWorkerItemCapabilities(item);
  const allowed = capabilities.canPause
    || capabilities.canResume
    || capabilities.canRetry
    || capabilities.canCancel
    || capabilities.canObserve;

  return {
    allowed,
    blockReason: allowed
      ? undefined
      : 'Este trabajo no admite acciones operativas en su estado actual.',
  };
}
