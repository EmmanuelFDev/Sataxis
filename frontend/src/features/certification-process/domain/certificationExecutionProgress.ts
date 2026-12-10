import type { ExecutionQueueItem, ExecutionQueueProgressUpdate } from '@/features/worker-operations/workerOperationsTypes';
import type { CertificationCampaignRunLiveProgressDto, CertificationCampaignRunSummaryDto } from './certificationExecution.types';

const TERMINAL_QUEUE_STATUSES = new Set(['Completed', 'Failed', 'Cancelled', 'Rejected']);

export const CERTIFICATION_PROGRESS_FALLBACK_INTERVAL_MS = 15_000;

export function certificationRunHasActiveJob(run: Pick<CertificationCampaignRunSummaryDto, 'status' | 'progress'>): boolean {
  return run.progress ? !run.progress.isTerminal : run.status === 'Queued' || run.status === 'Running' || run.status === 'Paused';
}

export function certificationProgressPresentation(percent: number): {
  phaseLabel: string;
  countLabel: 'personas' | 'fuentes' | 'accesos' | 'hitos' | '';
} {
  if (percent < 5) return { phaseLabel: 'Preparación', countLabel: 'personas' };
  if (percent < 65) return { phaseLabel: 'Descubrimiento', countLabel: 'fuentes' };
  if (percent < 85) return { phaseLabel: 'Captura', countLabel: 'fuentes' };
  if (percent < 90) return { phaseLabel: 'Accesos', countLabel: 'accesos' };
  return { phaseLabel: percent < 100 ? 'Cierre' : 'Completada', countLabel: 'hitos' };
}

export function toCertificationRunLiveProgress(
  item: ExecutionQueueItem,
): CertificationCampaignRunLiveProgressDto {
  const overall = item.overallSummary;
  return {
    queueItemId: item.id,
    status: overall?.status ?? item.status,
    isTerminal: overall?.isTerminal ?? TERMINAL_QUEUE_STATUSES.has(item.status),
    progressPercent: Math.max(0, Math.min(100, overall?.progressPercent ?? item.progressPercent ?? 0)),
    progressCurrent: overall?.progressCurrent ?? item.progressCurrent ?? 0,
    progressTotal: overall?.progressTotal ?? item.progressTotal ?? 0,
    progressMessage: overall?.progressMessage ?? item.progressMessage ?? '',
    errorMessage: item.errorMessage ?? '',
    lastProgressAt: item.lastProgressAt ?? null,
    pauseRequested: item.pauseRequested,
    cancelRequested: item.cancelRequested,
  };
}

export function certificationProgressFromUpdate(
  update: ExecutionQueueProgressUpdate,
): CertificationCampaignRunLiveProgressDto {
  return {
    queueItemId: update.queueItemId,
    status: update.status,
    isTerminal: TERMINAL_QUEUE_STATUSES.has(update.status),
    progressPercent: Math.max(0, Math.min(100, update.progressPercent)),
    progressCurrent: Math.max(0, update.progressCurrent),
    progressTotal: Math.max(0, update.progressTotal),
    progressMessage: update.progressMessage,
    errorMessage: '',
    lastProgressAt: update.occurredAt,
  };
}

export function selectNewestCertificationProgress(
  realtimeProgress: CertificationCampaignRunLiveProgressDto | null,
  restProgress: CertificationCampaignRunLiveProgressDto | null | undefined,
): CertificationCampaignRunLiveProgressDto | null {
  if (!realtimeProgress) return restProgress ?? null;
  if (!restProgress) return realtimeProgress;
  if (String(realtimeProgress.queueItemId) !== String(restProgress.queueItemId)) return realtimeProgress;
  if ((realtimeProgress.pauseRequested === undefined && restProgress.pauseRequested !== undefined)
    || (realtimeProgress.cancelRequested === undefined && restProgress.cancelRequested !== undefined)) {
    realtimeProgress = { ...realtimeProgress,
      pauseRequested: realtimeProgress.pauseRequested ?? restProgress.pauseRequested,
      cancelRequested: realtimeProgress.cancelRequested ?? restProgress.cancelRequested };
  }
  // La fecha viene del productor. Un reintento real puede bajar el porcentaje;
  // una respuesta HTTP o un aviso atrasado no puede reemplazar un estado posterior.
  if (realtimeProgress.lastProgressAt && restProgress.lastProgressAt) {
    const incomingAt = Date.parse(realtimeProgress.lastProgressAt);
    const previousAt = Date.parse(restProgress.lastProgressAt);
    if (Number.isFinite(incomingAt) && Number.isFinite(previousAt) && incomingAt !== previousAt) {
      return incomingAt > previousAt ? realtimeProgress : restProgress;
    }
  }
  if (restProgress.isTerminal !== realtimeProgress.isTerminal) {
    return restProgress.isTerminal ? restProgress : realtimeProgress;
  }
  if (restProgress.progressPercent !== realtimeProgress.progressPercent) {
    return restProgress.progressPercent > realtimeProgress.progressPercent
      ? restProgress
      : realtimeProgress;
  }
  if (restProgress.progressTotal === realtimeProgress.progressTotal
    && restProgress.progressMessage === realtimeProgress.progressMessage
    && restProgress.progressCurrent > realtimeProgress.progressCurrent) return restProgress;
  if (restProgress.status === realtimeProgress.status
    && restProgress.progressCurrent === realtimeProgress.progressCurrent
    && restProgress.progressTotal === realtimeProgress.progressTotal
    && restProgress.errorMessage && !realtimeProgress.errorMessage) return restProgress;
  return realtimeProgress;
}
