import type { AdministrativeClosureInfo } from '../api/workerOperations.dto';

export type WorkerStatusGlow = 'emerald' | 'amber' | 'rose' | 'slate' | 'blue';

export interface WorkerStatusMeta {
  label: string;
  compactLabel?: string;
  baseLabel?: string;
  qualifier?: string;
  glowColor: WorkerStatusGlow;
  isTerminal: boolean;
  rawStatus: string;
}

export interface WorkerDerivedStatusSource {
  status: string;
  administrativeClosure?: AdministrativeClosureInfo | null;
  childSummary?: {
    total?: number;
    pending?: number;
    running?: number;
    paused?: number;
    completed?: number;
    failed?: number;
    failedRequiringAttention?: number;
    historicalFailed?: number;
    rejected?: number;
    cancelled?: number;
  } | null;
  overallSummary?: {
    status?: string | null;
    progressPercent?: number | null;
    progressCurrent?: number | null;
    progressTotal?: number | null;
  } | null;
}

export function getDerivedFailureCounts(children: WorkerDerivedStatusSource['childSummary']) {
  return {
    attention: children?.failedRequiringAttention ?? children?.failed ?? 0,
    historical: children?.historicalFailed ?? 0,
  };
}

export interface OperationalProgressSource extends WorkerDerivedStatusSource {
  progressPercent?: number | null;
  progressCurrent?: number | null;
  progressTotal?: number | null;
}

export interface OperationalEffectiveProgress {
  percent: number;
  current: number;
  total: number;
  activeDerived: number;
  failedDerived: number;
  usesDerivedWork: boolean;
  visualStatus: string;
}

/**
 * Unifica el avance efectivo entre Tareas de Cambios y Operaciones del Worker.
 * Cuando el trabajo raíz ya finalizó (`Completed`) y generó trabajos derivados,
 * el progreso real y su color reflejan el avance agregado de los derivados.
 */
export function getOperationalEffectiveProgress(
  item: OperationalProgressSource,
): OperationalEffectiveProgress {
  const children = item.childSummary;
  const activeDerived = (children?.pending ?? 0)
    + (children?.running ?? 0)
    + (children?.paused ?? 0);
  const failedDerived = getDerivedFailureCounts(children).attention + (children?.rejected ?? 0);
  const childTotal = children?.total ?? 0;
  const usesDerivedWork = item.status === 'Completed' && childTotal > 0;

  if (!usesDerivedWork || !children) {
    const rawPercent = item.progressPercent ?? item.overallSummary?.progressPercent ?? 0;
    const rawCurrent = item.progressCurrent ?? item.overallSummary?.progressCurrent ?? 0;
    const rawTotal = item.progressTotal ?? item.overallSummary?.progressTotal ?? 0;
    const aggregateStatus = item.overallSummary?.status;
    let visualStatus = item.status;

    if (item.status === 'Completed') {
      if (aggregateStatus === 'Running') {
        visualStatus = 'Running';
      } else if (aggregateStatus === 'Failed' || aggregateStatus === 'Rejected') {
        visualStatus = 'Failed';
      }
    }

    return {
      percent: Math.min(100, Math.max(0, rawPercent)),
      current: rawCurrent,
      total: rawTotal,
      activeDerived,
      failedDerived,
      usesDerivedWork: false,
      visualStatus,
    };
  }

  const terminal = (children.completed ?? 0) + (children.failed ?? 0)
    + (children.rejected ?? 0) + (children.cancelled ?? 0);
  const visualStatus = activeDerived > 0
    ? 'Running'
    : failedDerived > 0
      ? 'Failed'
      : 'Completed';

  return {
    percent: Math.min(100, Math.max(0, Math.round((terminal * 100) / childTotal))),
    current: terminal,
    total: childTotal,
    activeDerived,
    failedDerived,
    usesDerivedWork: true,
    visualStatus,
  };
}

const KNOWN_STATUS_MAP: Record<string, { label: string; glowColor: WorkerStatusGlow; isTerminal: boolean }> = {
  Queued: { label: 'En cola', glowColor: 'slate', isTerminal: false },
  Scheduled: { label: 'Programado', glowColor: 'slate', isTerminal: false },
  Running: { label: 'En ejecución', glowColor: 'blue', isTerminal: false },
  Paused: { label: 'Pausado', glowColor: 'amber', isTerminal: false },
  Retry: { label: 'Reintento programado', glowColor: 'blue', isTerminal: false },
  Completed: { label: 'Completado', glowColor: 'emerald', isTerminal: true },
  Failed: { label: 'Fallido', glowColor: 'rose', isTerminal: true },
  HistoricalFailure: { label: 'Error histórico', glowColor: 'slate', isTerminal: true },
  Cancelled: { label: 'Cancelado', glowColor: 'slate', isTerminal: true },
  Rejected: { label: 'Rechazado', glowColor: 'rose', isTerminal: true },
};

export function getWorkerStatusMeta(status: string | undefined | null): WorkerStatusMeta {
  const normalized = (status || '').trim();
  const known = KNOWN_STATUS_MAP[normalized];
  if (known) {
    return {
      label: known.label,
      glowColor: known.glowColor,
      isTerminal: known.isTerminal,
      rawStatus: normalized,
    };
  }
  return {
    label: normalized || 'Sin estado',
    glowColor: 'slate',
    isTerminal: false,
    rawStatus: normalized,
  };
}

/**
 * Distingue el ciclo de vida directo del trabajo del resultado agregado de sus
 * descendientes. Un orquestador puede haber terminado correctamente y, aun así,
 * contener trabajos derivados fallidos.
 */
export function getWorkerEffectiveStatusMeta(item: WorkerDerivedStatusSource): WorkerStatusMeta {
  const direct = getWorkerStatusMeta(item.status);
  if (item.status === 'Failed' && item.administrativeClosure) {
    return { ...direct, label: 'Fallido (seguimiento cerrado)', baseLabel: 'Fallido',
      qualifier: '(seguimiento cerrado)', glowColor: 'slate' };
  }
  if (item.status !== 'Completed') return direct;

  const children = item.childSummary;
  const { attention, historical } = getDerivedFailureCounts(children);
  const failed = attention + (children?.rejected ?? 0);
  const active = (children?.pending ?? 0) + (children?.running ?? 0) + (children?.paused ?? 0);
  const cancelled = children?.cancelled ?? 0;
  const aggregateStatus = item.overallSummary?.status;

  if (failed > 0 || children?.failedRequiringAttention === undefined
      && (aggregateStatus === 'Failed' || aggregateStatus === 'Rejected')) {
    return {
      ...getWorkerStatusMeta('Failed'),
      label: 'Completado (con errores derivados)',
      compactLabel: 'Completado con errores',
      baseLabel: 'Completado',
      qualifier: '(con errores derivados)',
      rawStatus: item.status,
    };
  }

  if (active > 0 || aggregateStatus === 'Running') {
    return {
      ...getWorkerStatusMeta('Running'),
      label: 'Completado (con trabajos derivados en curso)',
      baseLabel: 'Completado',
      qualifier: '(con trabajos derivados en curso)',
      rawStatus: item.status,
    };
  }

  if (historical > 0) {
    return { ...direct, label: 'Completado (con errores históricos)', baseLabel: 'Completado',
      qualifier: '(con errores históricos)', glowColor: 'slate' };
  }

  if (cancelled > 0 || aggregateStatus === 'Cancelled') {
    return {
      ...getWorkerStatusMeta('Cancelled'),
      label: 'Completado (con cancelaciones derivadas)',
      baseLabel: 'Completado',
      qualifier: '(con cancelaciones derivadas)',
      rawStatus: item.status,
    };
  }

  return direct;
}

export const WORKER_STATUS_OPTIONS = [
  { value: '', label: 'Todos' },
  { value: 'Running', label: 'En ejecución' },
  { value: 'Queued', label: 'En cola' },
  { value: 'Scheduled', label: 'Programado' },
  { value: 'Paused', label: 'Pausado' },
  { value: 'Retry', label: 'Reintento' },
  { value: 'Failed', label: 'Fallidos' },
  { value: 'Completed', label: 'Completados' },
  { value: 'Cancelled', label: 'Cancelados' },
  { value: 'Rejected', label: 'Rechazado' },
] as const;
