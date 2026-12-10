import type { ExecutionQueueItem, QueueAction, QueueCount } from './workerOperationsTypes';
import { formatUtcInSystemTimeZone } from '../../services/systemTimeZone';
export { translateGovernedOperationWaitingReason as translateWaitingReason } from '@/shared/governed-operations/governedOperationWaitingReasonPresentation';

export function queryPart(key: string, value: string) {
  return value.trim() ? `&${key}=${encodeURIComponent(value.trim())}` : '';
}

export function boundedNumber(value: string, min: number, max: number) {
  const parsed = Number(value);
  if (!Number.isFinite(parsed)) return min;
  return Math.max(min, Math.min(max, Math.trunc(parsed)));
}

export function shortDate(value: string | null | undefined, ianaTimeZone: string) {
  if (!value) return '-';
  return formatUtcInSystemTimeZone(value, ianaTimeZone);
}

export function compactDate(value: string | null | undefined, ianaTimeZone: string) {
  return shortDate(value, ianaTimeZone);
}

export function translateStatus(status: string) {
  const map: Record<string, string> = {
    Queued: 'En cola',
    Scheduled: 'Programado',
    Running: 'En ejecución',
    Paused: 'Pausado',
    Retry: 'Reintento programado',
    Completed: 'Completado',
    Failed: 'Fallido',
    Cancelled: 'Cancelado',
    Rejected: 'Rechazado',
    Created: 'Solicitado',
    PendingApproval: 'Pendiente de aprobación',
    Approved: 'Aprobado',
    PendingExecution: 'Pendiente de ejecución',
    PendingResolution: 'Pendiente de resolver identidad',
    PendingObservation: 'Pendiente de consultar el acceso externo',
    PendingVerification: 'Pendiente de verificación',
    VerificationPending: 'Pendiente de verificación',
    Verified: 'Verificado',
    Executed: 'Ejecutado',
    Closed: 'Cerrado',
    Deleted: 'Eliminado',
    Requested: 'Solicitado',
    Acknowledged: 'Confirmado',
    Pending: 'Pendiente',
    Online: 'En línea',
    Offline: 'Fuera de línea',
    Idle: 'Disponible',
    Standby: 'En espera de capacidad',
    Active: 'Activo',
    Inactive: 'Inactivo',
  };
  return typeof map[status] === 'string' ? map[status] : status ? `Estado no reconocido (${status})` : 'Sin estado registrado';
}


export function permissionOperationResult(item: ExecutionQueueItem) {
  if (!['GrantPermission', 'RevokePermission', 'AccessRemediationExecution'].includes(item.jobType)) return null;
  try {
    const result = JSON.parse(item.resultJson || '{}') as Record<string, unknown>;
    const status = String(result.status ?? result.Status ?? '');
    const errorMessage = String(result.errorMessage ?? result.ErrorMessage ?? '');
    return status ? { status, errorMessage } : null;
  } catch {
    return null;
  }
}

export function translateAction(action: QueueAction) {
  const map: Record<QueueAction, string> = { retry: 'Reintento', pause: 'Pausa', resume: 'Reanudación', cancel: 'Cancelación', observe: 'Consulta sin modificaciones' };
  return map[action];
}

export function translateQueueName(queueName: string) {
  const map: Record<string, string> = {
    certification: 'Certificaciones',
    'iam-access': 'Asignación de accesos',
    imports: 'Importaciones',
    'platform-remediation': 'Remediaciones',
    reports: 'Reportes',
    'report-views': 'Consultas de reportes',
    notifications: 'Notificaciones',
    scheduled: 'Procesos programados',
    default: 'General',
  };
  return map[queueName] ?? queueName;
}


export function translateLogLevel(level: string) {
  const map: Record<string, string> = {
    Information: 'Información',
    Warning: 'Advertencia',
    Error: 'Error',
    Debug: 'Depuración',
    Trace: 'Traza',
    Critical: 'Crítico',
  };
  return map[level] ?? level;
}

export function translateCommandType(commandType: string) {
  const map: Record<string, string> = {
    pause: 'Pausar procesamiento',
    resume: 'Reanudar procesamiento',
    reload: 'Aplicar configuración',
    'restart-service': 'Reinicio seguro',
    Pause: 'Pausar procesamiento',
    Resume: 'Reanudar procesamiento',
    Reload: 'Aplicar configuración',
    ReloadConfiguration: 'Aplicar configuración',
    RestartService: 'Reinicio seguro',
    StopService: 'Detener servicio',
  };
  return map[commandType] ?? commandType;
}

export function aggregateQueueRows(rows: QueueCount[]) {
  const map = new Map<string, number>();
  rows.forEach(row => map.set(row.queueName, (map.get(row.queueName) ?? 0) + row.count));
  return Array.from(map.entries()).map(([key, count]) => ({ key: translateQueueName(key), count })).sort((a, b) => b.count - a.count || a.key.localeCompare(b.key));
}

export function canPause(status: string) {
  return !['Completed', 'Failed', 'Cancelled', 'Rejected'].includes(status);
}

export function canRetry(status: string) {
  return ['Failed', 'Cancelled', 'Retry', 'Paused'].includes(status);
}

export function canCancel(status: string, blockReason?: string | null) {
  return !blockReason && ['Queued', 'Scheduled', 'Running', 'Paused', 'Retry', 'Failed'].includes(status);
}

export function hasActiveWait(item: Pick<ExecutionQueueItem, 'status' | 'waitingForResource' | 'waitingReasonCode'>) {
  return ['Queued', 'Scheduled', 'Paused', 'Retry'].includes(item.status)
    && Boolean(item.waitingForResource || item.waitingReasonCode);
}
