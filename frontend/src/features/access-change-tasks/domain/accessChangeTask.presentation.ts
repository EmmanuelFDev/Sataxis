import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import type { AccessChangeTask } from './accessChangeTask.types';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';
import { translateStatus } from '@/features/worker-operations/domain/workerOperationPresentation';
import {
  getOperationalEffectiveProgress,
  type OperationalEffectiveProgress,
} from '@/features/worker-operations/domain/workerOperationStatus';

export interface StatusPresentation {
  label: string;
  baseLabel: string;
  qualifier?: string;
  variant: 'success' | 'warning' | 'danger' | 'info' | 'neutral';
}

export type AccessChangeTaskEffectiveProgress = OperationalEffectiveProgress;

export function getAccessChangeTaskEffectiveProgress(
  task: AccessChangeTask,
): AccessChangeTaskEffectiveProgress {
  return getOperationalEffectiveProgress(task);
}

export type ModelChangeLifecycleStatus =
  | 'PendingApproval'
  | 'PendingExecution'
  | 'Scheduled'
  | 'Queued'
  | 'Running'
  | 'Retry'
  | 'Completed'
  | 'Failed'
  | 'Rejected'
  | 'Cancelled'
  | 'Other';

/**
 * El estado tecnico Paused cubre dos etapas de negocio distintas. El snapshot
 * es la fuente canonica para distinguirlas; parsedResult conserva compatibilidad
 * con tareas historicas que aun no tienen snapshot.
 */
export function resolveModelChangeLifecycleStatus(task: AccessChangeTask): ModelChangeLifecycleStatus {
  if (task.executor === 'Api') {
    switch (task.applicationStatus) {
      case 'Applied': return 'Completed';
      case 'Withdrawn': return 'Cancelled';
      case 'Accepted': return 'PendingExecution';
      case 'PendingApproval': return 'PendingApproval';
      case 'Rejected': return 'Rejected';
      case 'Failed': return 'Failed';
      default: return 'Other';
    }
  }
  if (task.status === 'Paused') {
    if (task.snapshot?.status === 'PendingExecution') return 'PendingExecution';
    if (task.snapshot?.status === 'PendingApproval') return 'PendingApproval';
    return task.parsedResult.approved ? 'PendingExecution' : 'PendingApproval';
  }

  if (
    task.status === 'Scheduled'
    || task.status === 'Queued'
    || task.status === 'Running'
    || task.status === 'Retry'
    || task.status === 'Completed'
    || task.status === 'Failed'
    || task.status === 'Rejected'
    || task.status === 'Cancelled'
  ) {
    return task.status;
  }

  return 'Other';
}

export function getModelChangeStatusPresentation(task: AccessChangeTask): StatusPresentation {
  const status = resolveModelChangeLifecycleStatus(task);
  const result = task.parsedResult;
  if (task.executor === 'Api') {
    switch (task.applicationStatus) {
      case 'Applied': return { label: 'Aplicada', baseLabel: 'Aplicada', variant: 'success' };
      case 'Accepted': return { label: 'Aplicación por confirmar', baseLabel: 'Aplicación por confirmar', variant: 'warning' };
      case 'PendingReason': return { label: 'Pendiente de motivo', baseLabel: 'Pendiente de motivo', variant: 'warning' };
      case 'Withdrawn': return { label: 'Retirada', baseLabel: 'Retirada', variant: 'neutral' };
      case 'Failed': return { label: 'Error de aplicación', baseLabel: 'Error de aplicación', variant: 'danger' };
    }
  }

  if (status === 'Cancelled' && result.extended) {
    return { label: 'Prorrogada', baseLabel: 'Prorrogada', variant: 'neutral' };
  }
  if (status === 'Cancelled') {
    return { label: 'Revertida', baseLabel: 'Revertida', variant: 'neutral' };
  }
  if (status === 'Rejected') {
    return { label: 'Rechazada', baseLabel: 'Rechazada', variant: 'danger' };
  }
  if (status === 'Failed') {
    return { label: 'Fallida', baseLabel: 'Fallida', variant: 'danger' };
  }
  if (status === 'PendingApproval') {
    return { label: 'Pendiente de aprobación', baseLabel: 'Pendiente de aprobación', variant: 'warning' };
  }
  if (status === 'PendingExecution') {
    return { label: 'Pendiente de ejecución', baseLabel: 'Pendiente de ejecución', variant: 'info' };
  }
  if (status === 'Scheduled') {
    return { label: 'Programada', baseLabel: 'Programada', variant: 'warning' };
  }
  if (status === 'Queued') {
    return { label: 'En cola', baseLabel: 'En cola', variant: 'warning' };
  }
  if (status === 'Running') {
    return { label: 'En ejecución', baseLabel: 'En ejecución', variant: 'info' };
  }
  if (status === 'Completed') {
    const { attention, historical } = getDerivedFailureCounts(task.childSummary);
    const failedDerived = attention + (task.childSummary?.rejected ?? 0);
    const activeDerived = (task.childSummary?.pending ?? 0)
      + (task.childSummary?.running ?? 0)
      + (task.childSummary?.paused ?? 0);
    if (activeDerived > 0) {
      return {
        label: 'En ejecución (trabajos derivados)',
        baseLabel: 'En ejecución',
        qualifier: '(trabajos derivados)',
        variant: 'info',
      };
    }
    if (failedDerived > 0) {
      return {
        label: 'Completada (con errores derivados)',
        baseLabel: 'Completada',
        qualifier: '(con errores derivados)',
        variant: 'warning',
      };
    }
    if (historical > 0) {
      return { label: 'Completada (con errores históricos)', baseLabel: 'Completada',
        qualifier: '(con errores históricos)', variant: 'neutral' };
    }
    if ((task.childSummary?.cancelled ?? 0) > 0) {
      return {
        label: 'Completada (con cancelaciones derivadas)',
        baseLabel: 'Completada',
        qualifier: '(con cancelaciones derivadas)',
        variant: 'warning',
      };
    }
    return { label: 'Completada', baseLabel: 'Completada', variant: 'success' };
  }
  if (status === 'Retry') {
    return { label: 'Reintento', baseLabel: 'Reintento', variant: 'warning' };
  }

  const fallbackLabel = translateStatus(task.status);
  return { label: fallbackLabel, baseLabel: fallbackLabel, variant: 'neutral' };
}

export function formatOperationalDate(utcValue: string | null | undefined, ianaTimeZone: string): string {
  if (!utcValue) return '—';
  return formatUtcInSystemTimeZone(utcValue, ianaTimeZone);
}

export function getShortId(id: string): string {
  if (!id) return '';
  const firstBlock = id.split('-')[0];
  return firstBlock || id.slice(0, 8);
}

export function getProgressColorClass(percent: number, status: string): string {
  if (status === 'Failed' || status === 'Rejected') return 'bg-rose-500';
  if (status === 'Completed') return 'bg-emerald-500';
  if (percent > 0) return 'bg-blue-500';
  return 'bg-neutral-400 dark:bg-neutral-600';
}

export function getModelChangeResultLines(task: AccessChangeTask): string[] {
  const lines: string[] = [];

  if (task.errorMessage) {
    lines.push(`Error: ${task.errorMessage}`);
  }

  if (task.waitingForExecutionQueueItemId) {
    const reason = task.waitingReasonCode ? ` (${task.waitingReasonCode})` : '';
    const res = task.waitingForResource ? ` por ${task.waitingForResource}` : '';
    lines.push(`En espera de trabajo bloqueador ${task.waitingForExecutionQueueItemId.slice(0, 8)}${res}${reason}`);
  } else if (task.waitingForResource) {
    lines.push(`En espera de recurso: ${task.waitingForResource}`);
  }

  if (task.workerDispatch?.blockReason) {
    lines.push(`Despacho bloqueado: ${task.workerDispatch.blockReason}`);
  } else if (task.workerDispatch?.status === 'DispatchFailed') {
    lines.push('Fallo al despachar al Worker.');
  }

  if (task.parsedResult.failed > 0) {
    lines.push(`${task.parsedResult.failed} con error de procesamiento.`);
  }

  const childSummary = task.childSummary;
  if (childSummary?.total) {
    const { attention, historical } = getDerivedFailureCounts(childSummary);
    const failedDerived = attention + childSummary.rejected;
    if (failedDerived > 0) {
      lines.push(`El cambio principal finalizó, pero ${failedDerived} de ${childSummary.total} trabajos derivados fallaron.`);
    }
    if (historical > 0) {
      lines.push(`${historical} ${historical === 1 ? 'error derivado en el historial' : 'errores derivados en el historial'}.`);
    }
  }

  if (task.snapshot?.revertedAt) {
    lines.push('Cambio del modelo revertido.');
  } else if (task.snapshot?.appliedAt) {
    lines.push('Cambio del modelo aplicado.');
  }
  if (task.parsedResult.applied !== null && task.parsedResult.reconciledPersons !== null
    && (task.parsedResult.applied > 0 || !task.parsedResult.queued)) {
    const count = task.parsedResult.applied;
    lines.push(`${count} ${count === 1 ? 'identidad procesada' : 'identidades procesadas'} correctamente.`);
  }
  if (task.parsedResult.queued !== null && task.parsedResult.queued > 0) {
    const count = task.parsedResult.queued;
    lines.push(`${count} ${count === 1 ? 'reconciliación encolada' : 'reconciliaciones encoladas'}.`);
  }

  if (lines.length === 0 && task.summary) {
    lines.push(task.summary);
  }

  return lines;
}
