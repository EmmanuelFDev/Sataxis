import type { QueueCountDto, QueueMetricsDto, WorkerSettingsDto } from '../api/workerOperations.dto';
import { translateQueueName } from './workerOperationPresentation';

export interface WorkerActivityStats {
  completedToday: number;
  failedToday: number;
  cancelledToday: number;
  retry: number;
  averageDurationSeconds: number;
  averageDurationFormatted: string;
}

export interface WorkerExecutiveKpis {
  isPaused: boolean;
  statusLabel: string;
  statusDescription: string;
  workersOnline: number;
  pendingCount: number;
  runningCount: number;
  errorsTodayCount: number;
  failedTodayCount: number;
  retryCount: number;
}

export interface QueueDistributionRow {
  id: string;
  queueName: string;
  queueTranslated: string;
  count: number;
}

export function formatDurationSeconds(seconds: number): string {
  if (!seconds || seconds <= 0) return '0 s';
  if (seconds < 60) return `${Math.round(seconds)} s`;
  const minutes = Math.floor(seconds / 60);
  const remainingSeconds = Math.round(seconds % 60);
  if (minutes < 60) {
    return remainingSeconds > 0 ? `${minutes}m ${remainingSeconds}s` : `${minutes}m`;
  }
  const hours = Math.floor(minutes / 60);
  const remainingMinutes = minutes % 60;
  return `${hours}h ${remainingMinutes}m`;
}

export function calculateExecutiveKpis(
  metrics: QueueMetricsDto | null,
  settings: WorkerSettingsDto | null,
  isPausedOverride?: boolean
): WorkerExecutiveKpis {
  const isPaused = isPausedOverride ?? Boolean(settings?.paused ?? metrics?.processingPaused ?? metrics?.settings?.paused);
  const workersOnline = metrics?.workersOnline ?? metrics?.workers?.length ?? 0;
  const pendingCount = metrics?.pending ?? 0;
  const runningCount = metrics?.running ?? 0;
  const failedTodayCount = metrics?.failedToday ?? 0;
  const retryCount = metrics?.retry ?? 0;
  const errorsTodayCount = failedTodayCount + retryCount;

  return {
    isPaused,
    statusLabel: isPaused ? 'Pausado' : 'Activo',
    statusDescription: `${workersOnline} ${workersOnline === 1 ? 'instancia conectada' : 'instancias conectadas'}`,
    workersOnline,
    pendingCount,
    runningCount,
    errorsTodayCount,
    failedTodayCount,
    retryCount,
  };
}

export function calculateActivityStats(metrics: QueueMetricsDto | null): WorkerActivityStats {
  const completedToday = metrics?.completedToday ?? 0;
  const failedToday = metrics?.failedToday ?? 0;
  const cancelledToday = metrics?.cancelledToday ?? 0;
  const retry = metrics?.retry ?? 0;
  const averageDurationSeconds = metrics?.averageDurationSeconds ?? 0;

  return {
    completedToday,
    failedToday,
    cancelledToday,
    retry,
    averageDurationSeconds,
    averageDurationFormatted: formatDurationSeconds(averageDurationSeconds),
  };
}

export function aggregateQueueDistribution(rows: QueueCountDto[]): QueueDistributionRow[] {
  const map = new Map<string, number>();
  rows.forEach(row => {
    map.set(row.queueName, (map.get(row.queueName) ?? 0) + row.count);
  });

  return Array.from(map.entries())
    .map(([queueName, count]) => ({
      id: queueName,
      queueName,
      queueTranslated: translateQueueName(queueName),
      count,
    }))
    .sort((a, b) => b.count - a.count || a.queueTranslated.localeCompare(b.queueTranslated));
}
