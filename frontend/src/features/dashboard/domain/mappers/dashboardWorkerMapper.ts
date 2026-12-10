import type {
  DashboardCampaign,
  WorkerQueueMetrics,
} from '../types/dashboardApiTypes';
import type {
  CompactWorkerState,
  WorkerOperationalState,
} from '../types/dashboardViewModels';
import { workerOperationNavigation } from '@/features/worker-operations/domain/workerOperationsNavigation';

/** Evalúa el estado operativo del Worker en un orden explícito y estable. */
export function computeWorkerOperationalState(
  workerQueue: WorkerQueueMetrics | null,
): {
  state: WorkerOperationalState;
  stateLabel: string;
  stalledMessage?: string;
  readyPendingCount: number;
} {
  if (!workerQueue) {
    return {
      state: 'unknown',
      stateLabel: 'Sin información',
      readyPendingCount: 0,
    };
  }

  const hasHeartbeat = Boolean(workerQueue.lastHeartbeatAt);
  const isHeartbeatStale =
    workerQueue.lastHeartbeatAt &&
    Date.now() - new Date(workerQueue.lastHeartbeatAt).getTime() > 5 * 60 * 1000;
  const isOffline = (!hasHeartbeat || isHeartbeatStale) && workerQueue.workersOnline === 0;

  if (isOffline) {
    return { state: 'offline', stateLabel: 'Sin conexión', readyPendingCount: 0 };
  }

  if (workerQueue.processingPaused ?? workerQueue.settings?.paused) {
    return { state: 'paused', stateLabel: 'Pausado', readyPendingCount: 0 };
  }

  const disabledQueues = new Set(
    (workerQueue.disabledQueues ?? workerQueue.settings?.queues.filter(queue => !queue.enabled)
      .map(queue => queue.queueName) ?? []).map(name => name.toLowerCase()),
  );
  const utcThreshold = workerQueue.utc ? new Date(workerQueue.utc).getTime() : Date.now();
  const readyPendingItems = (workerQueue.pendingItems ?? []).filter((item) => {
    // El backlog incluye pausas por aprobación y despacho; esas tareas todavía no son ejecutables.
    if (!['Queued', 'Scheduled', 'Retry'].includes(item.status)) return false;
    if (item.pauseRequested || item.cancelRequested) return false;
    if (disabledQueues.has(item.queueName.toLowerCase())) return false;
    if (!item.availableAt) return true;
    return new Date(item.availableAt).getTime() <= utcThreshold;
  });
  const readyPendingCount = readyPendingItems.length;

  const workersCount = workerQueue.workersOnline;
  const workersText = `${workersCount} ${workersCount === 1 ? 'worker' : 'workers'}`;

  if (readyPendingCount > 0 && workerQueue.workersOnline > 0 && workerQueue.running === 0) {
    return {
      state: 'stalled',
      stateLabel: `En espera`,
      stalledMessage: `${readyPendingCount} ${readyPendingCount === 1 ? 'tarea disponible' : 'tareas disponibles'} y ningún proceso activo`,
      readyPendingCount,
    };
  }

  if (workerQueue.running > 0) {
    return { state: 'running', stateLabel: `Operativo · ${workersText}`, readyPendingCount };
  }

  return { state: 'waiting', stateLabel: 'En espera', readyPendingCount };
}

function formatWorkerJobType(jobType: string): string {
  const labels: Record<string, string> = {
    ConnectorRead: 'Lectura de conectores',
    IdentityImport: 'Importación de identidades',
    Reconciliation: 'Reconciliación de accesos',
    Certification: 'Certificación de accesos',
    CampaignReminder: 'Recordatorios de campaña',
    Report: 'Generación de reportes',
    EvidenceRetention: 'Retención de evidencias',
    'CertificationCampaign.Execute': 'Ejecución de campaña de certificación',
  };
  const fallbackLabel = jobType.replace(/([a-z])([A-Z])/g, '$1 $2').trim();
  return labels[jobType] ?? (fallbackLabel || 'Proceso del Worker');
}

function campaignIdFromPayload(payloadJson: string): string | null {
  try {
    const payload = JSON.parse(payloadJson) as Record<string, unknown>;
    const campaignId = payload.campaignPublicId ?? payload.campaignId;
    return typeof campaignId === 'string' && campaignId.trim()
      ? campaignId.trim().toLowerCase()
      : null;
  } catch {
    return null;
  }
}

/** Traduce las métricas del Worker al modelo compacto de la pantalla. */
export function mapToCompactWorkerState(
  workerQueue: WorkerQueueMetrics | null,
  campaigns: DashboardCampaign[] = [],
): CompactWorkerState {
  if (!workerQueue) {
    return {
      state: 'unknown',
      stateLabel: 'Sin información',
      workersOnline: null,
      heartbeatRelativeText: '—',
      runningProcesses: [],
      monitorUrl: '/worker-operations',
      logsUrl: '/worker-logs',
    };
  }

  const { state, stateLabel, stalledMessage } = computeWorkerOperationalState(workerQueue);
  const campaignNamesById = new Map(
    campaigns.map((campaign) => [campaign.id.toLowerCase(), campaign.name]),
  );
  return {
    state,
    stateLabel,
    workersOnline: workerQueue.workersOnline,
    heartbeatRelativeText: '—',
    runningProcesses: workerQueue.runningItems.slice(0, 5).map((item) => {
      const campaignId = item.jobType === 'CertificationCampaign.Execute'
        ? campaignIdFromPayload(item.payloadJson)
        : null;
      const navigation = workerOperationNavigation(item.id, { status: 'Running' });
      return {
        id: item.id,
        title:
          (campaignId ? campaignNamesById.get(campaignId) : undefined) ??
          formatWorkerJobType(item.jobType),
        subtitle:
          item.progressMessage.trim() ||
          [item.operationType, item.queueName].filter(Boolean).join(' · ') ||
          'En ejecución',
        progress: item.progressPercent,
        total: item.progressTotal > 0 ? item.progressTotal : undefined,
        completed: item.progressTotal > 0 ? item.progressCurrent : undefined,
        to: navigation.to,
        state: navigation.state,
      };
    }),
    monitorUrl: '/worker-operations',
    logsUrl: '/worker-logs',
    stalledMessage,
  };
}
