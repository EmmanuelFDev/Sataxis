import type { EntityId } from '@/shared/entityId';
import type { ExecutionQueueRealtimeHandlers } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import type {
  CampaignRunRow,
  ExecutionQueueItemReferenceDto,
} from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from './certificationExecutionsApi';

type ExecutionQueueSubscription = (handlers: ExecutionQueueRealtimeHandlers) => () => void;

export type CertificationRunTrackingResult =
  | { status: 'ready'; runId: EntityId; run?: CampaignRunRow; queueItem?: ExecutionQueueItemReferenceDto }
  | { status: 'failed'; message: string; queueItem: ExecutionQueueItemReferenceDto }
  | { status: 'timeout'; queueItem?: ExecutionQueueItemReferenceDto };

export interface WaitForCertificationRunOptions {
  queueItemId?: EntityId;
  initialQueueItem?: ExecutionQueueItemReferenceDto;
  subscribe?: ExecutionQueueSubscription;
  realtimeConnected?: boolean;
  signal?: AbortSignal;
  timeoutMs?: number;
  queueFallbackIntervalMs?: number;
  runRetryDelaysMs?: readonly number[];
  runAvailabilitySignal?: Promise<EntityId | null>;
  loadRun?: (
    campaignId: EntityId,
    startedAfter: Date,
    signal?: AbortSignal
  ) => Promise<CampaignRunRow | null>;
  loadQueueItem?: (
    queueItemId: EntityId,
    signal?: AbortSignal
  ) => Promise<ExecutionQueueItemReferenceDto>;
  onQueueItem?: (queueItem: ExecutionQueueItemReferenceDto) => void;
}

const DEFAULT_RUN_RETRY_DELAYS_MS = [0, 500, 1_000, 2_000, 4_000, 8_000, 15_000] as const;

function abortError(): DOMException {
  return new DOMException('La espera de la ejecución fue cancelada.', 'AbortError');
}

function normalizeStatus(status: string): string {
  return status.trim().replace(/[\s_-]/g, '').toLowerCase();
}

function executionHasStarted(status: string): boolean {
  const normalized = normalizeStatus(status);
  return normalized === 'running'
    || normalized === 'processing'
    || normalized.startsWith('completed')
    || normalized === 'succeeded';
}

function executionFailed(status: string): boolean {
  const normalized = normalizeStatus(status);
  return normalized === 'failed'
    || normalized === 'cancelled'
    || normalized === 'canceled'
    || normalized === 'rejected';
}

function failureMessage(queueItem: ExecutionQueueItemReferenceDto): string {
  if (queueItem.errorMessage?.trim()) return queueItem.errorMessage.trim();
  if (queueItem.progressMessage?.trim()) return queueItem.progressMessage.trim();
  return normalizeStatus(queueItem.status) === 'cancelled'
    ? 'La ejecución fue cancelada antes de publicar un resultado.'
    : 'El worker no pudo iniciar la ejecución de la campaña.';
}

function sameId(left: EntityId, right: EntityId): boolean {
  return String(left) === String(right);
}

export function waitForCertificationRun(
  campaignId: EntityId,
  startedAfter: Date,
  {
    queueItemId,
    initialQueueItem,
    subscribe = () => () => undefined,
    realtimeConnected = false,
    signal,
    timeoutMs = 180_000,
    queueFallbackIntervalMs = 15_000,
    runRetryDelaysMs = DEFAULT_RUN_RETRY_DELAYS_MS,
    runAvailabilitySignal,
    loadRun = certificationExecutionsApi.fetchCampaignRunStartedAfter,
    loadQueueItem = certificationExecutionsApi.fetchQueueItem,
    onQueueItem,
  }: WaitForCertificationRunOptions
): Promise<CertificationRunTrackingResult> {
  return new Promise((resolve, reject) => {
    let settled = false;
    let connected = realtimeConnected;
    let latestQueueItem: ExecutionQueueItemReferenceDto | undefined;
    let lastQueueSignature = '';
    let runLookupAttempt = 0;
    let runLookupInFlight = false;
    let immediateRunLookupRequested = false;
    let runLookupTimer: ReturnType<typeof globalThis.setTimeout> | null = null;
    let queueFallbackTimer: ReturnType<typeof globalThis.setInterval> | null = null;
    let unsubscribe: () => void = () => undefined;

    const cleanup = () => {
      unsubscribe();
      signal?.removeEventListener('abort', handleAbort);
      globalThis.clearTimeout(timeoutTimer);
      if (runLookupTimer) globalThis.clearTimeout(runLookupTimer);
      if (queueFallbackTimer) globalThis.clearInterval(queueFallbackTimer);
    };

    const finish = (result: CertificationRunTrackingResult) => {
      if (settled) return;
      settled = true;
      cleanup();
      resolve(result);
    };

    const failWithAbort = () => {
      if (settled) return;
      settled = true;
      cleanup();
      reject(abortError());
    };

    function handleAbort() {
      failWithAbort();
    }

    const scheduleRunLookup = (delayMs?: number) => {
      if (settled || runLookupInFlight || runLookupTimer) return;
      const retryIndex = Math.min(runLookupAttempt, Math.max(0, runRetryDelaysMs.length - 1));
      const delay = delayMs ?? runRetryDelaysMs[retryIndex] ?? 15_000;
      runLookupTimer = globalThis.setTimeout(() => {
        runLookupTimer = null;
        void resolveRun();
      }, Math.max(0, delay));
    };

    const triggerImmediateRunLookup = () => {
      if (settled) return;
      if (runLookupInFlight) {
        immediateRunLookupRequested = true;
        return;
      }
      if (runLookupTimer) {
        globalThis.clearTimeout(runLookupTimer);
        runLookupTimer = null;
      }
      scheduleRunLookup(0);
    };

    const resolveRun = async () => {
      if (settled || runLookupInFlight) return;
      runLookupInFlight = true;
      try {
        const run = await loadRun(campaignId, startedAfter, signal);
        if (run) {
          finish({ status: 'ready', runId: run.id, run, queueItem: latestQueueItem });
          return;
        }
      } catch (cause) {
        if (signal?.aborted || (cause instanceof DOMException && cause.name === 'AbortError')) {
          failWithAbort();
          return;
        }
        // La consulta puntual puede fallar transitoriamente mientras el worker confirma el run.
      } finally {
        runLookupInFlight = false;
      }

      if (!settled) {
        runLookupAttempt += 1;
        if (immediateRunLookupRequested) {
          immediateRunLookupRequested = false;
          scheduleRunLookup(0);
        } else {
          scheduleRunLookup();
        }
      }
    };

    const stopQueueFallback = () => {
      if (!queueFallbackTimer) return;
      globalThis.clearInterval(queueFallbackTimer);
      queueFallbackTimer = null;
    };

    const handleQueueItem = (queueItem: ExecutionQueueItemReferenceDto) => {
      if (settled || !queueItemId || !sameId(queueItem.id, queueItemId)) return;
      latestQueueItem = queueItem;
      const signature = [
        queueItem.status,
        queueItem.progressPercent,
        queueItem.progressMessage,
        queueItem.errorMessage,
        queueItem.waitingReasonCode,
        queueItem.waitingForResource,
        queueItem.attempts,
      ].join('|');
      if (signature !== lastQueueSignature) {
        lastQueueSignature = signature;
        onQueueItem?.(queueItem);
      }

      if (executionFailed(queueItem.status)) {
        finish({ status: 'failed', message: failureMessage(queueItem), queueItem });
        return;
      }
      if (executionHasStarted(queueItem.status)) triggerImmediateRunLookup();
    };

    const refreshQueueItem = async () => {
      if (settled || !queueItemId) return;
      try {
        handleQueueItem(await loadQueueItem(queueItemId, signal));
      } catch (cause) {
        if (signal?.aborted || (cause instanceof DOMException && cause.name === 'AbortError')) {
          failWithAbort();
        }
        // Un error puntual no invalida el trabajo aceptado; el siguiente evento o fallback reintenta.
      }
    };

    const startQueueFallback = () => {
      if (settled || !queueItemId || queueFallbackTimer) return;
      void refreshQueueItem();
      queueFallbackTimer = globalThis.setInterval(() => {
        void refreshQueueItem();
      }, queueFallbackIntervalMs);
    };

    const timeoutTimer = globalThis.setTimeout(() => {
      finish({ status: 'timeout', queueItem: latestQueueItem });
    }, timeoutMs);

    void runAvailabilitySignal?.then(
      (runId) => {
        if (runId) {
          finish({ status: 'ready', runId, queueItem: latestQueueItem });
          return;
        }
        triggerImmediateRunLookup();
      },
      () => undefined
    );

    signal?.addEventListener('abort', handleAbort, { once: true });
    unsubscribe = subscribe({
      executionQueueProgressChanged: progress => {
        connected = true;
        stopQueueFallback();
        if (!queueItemId || !sameId(progress.queueItemId, queueItemId)) return;
        handleQueueItem({
          id: progress.queueItemId,
          status: progress.status,
          progressPercent: progress.progressPercent,
          progressCurrent: progress.progressCurrent,
          progressTotal: progress.progressTotal,
          progressMessage: progress.progressMessage,
        });
      },
      executionQueueJobsChanged: (queueItems) => {
        connected = true;
        stopQueueFallback();
        if (!queueItemId) return;
        const queueItem = queueItems.find(item => sameId(item.id, queueItemId));
        if (queueItem) handleQueueItem(queueItem);
      },
      reconnecting: () => {
        connected = false;
        startQueueFallback();
      },
      reconnected: () => {
        connected = true;
        stopQueueFallback();
        void refreshQueueItem();
      },
      closed: () => {
        connected = false;
        startQueueFallback();
      },
    });

    if (signal?.aborted) {
      failWithAbort();
      return;
    }

    if (queueItemId) {
      if (initialQueueItem) handleQueueItem(initialQueueItem);
      if (connected) void refreshQueueItem();
      else startQueueFallback();
    } else {
      // Una ejecución gobernada todavía no posee un trabajo de campaña. La
      // publicación del run o el sondeo por campaña completan la espera sin
      // cerrar prematuramente el formulario de alta.
      triggerImmediateRunLookup();
    }
  });
}
