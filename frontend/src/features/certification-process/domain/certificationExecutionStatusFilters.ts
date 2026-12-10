export const CERTIFICATION_EXECUTION_STATUS_FILTER_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Inactivas', value: 'idle' },
  { label: 'En cola', value: 'queued' },
  { label: 'En ejecución', value: 'running' },
  { label: 'Pausadas', value: 'paused' },
  { label: 'Canceladas', value: 'cancelled' },
  { label: 'Pendientes de verificación', value: 'pendingverification' },
  { label: 'Completadas con incidencias', value: 'completedwithincidents' },
  { label: 'Completadas', value: 'completed' },
  { label: 'Verificadas', value: 'verified' },
  { label: 'Fallidas', value: 'failed' },
  { label: 'Sin evidencia', value: 'noevidence' },
] as const;

export type CertificationExecutionStatusFilter = typeof CERTIFICATION_EXECUTION_STATUS_FILTER_OPTIONS[number]['value'];

export function isCertificationExecutionStatusFilter(value: string): value is CertificationExecutionStatusFilter {
  return CERTIFICATION_EXECUTION_STATUS_FILTER_OPTIONS.some(option => option.value === value);
}
