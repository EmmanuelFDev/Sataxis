import { api } from '@/services/api';
import { addDaysToSystemDate, systemLocalDateTimeToUtc } from '@/services/systemTimeZone';
import {
  WorkbenchDashboardSchema,
  WorkerQueueMetricsSchema,
} from '../domain/schemas/dashboardSchemas';
import type {
  WorkbenchDashboard,
  WorkerQueueMetrics,
} from '../domain/types/dashboardApiTypes';
import type { DashboardRangeMode } from '../domain/types/dashboardViewModels';

export function buildDashboardRangeQuery(
  mode: DashboardRangeMode,
  from: string,
  to: string,
  ianaTimeZone: string,
): string {
  const params = new URLSearchParams();
  params.set('range', mode);
  if (mode === 'custom') {
    if (from) params.set('from', systemLocalDateTimeToUtc(`${from}T00:00`, ianaTimeZone));
    if (to) {
      const nextDate = addDaysToSystemDate(`${to}T00:00`, 1);
      params.set('to', systemLocalDateTimeToUtc(`${nextDate}T00:00`, ianaTimeZone));
    }
  }
  return params.toString();
}

/**
 * Consulta el tablero ejecutivo consolidado de gobernanza y período.
 * Valida la respuesta contra el esquema estricto Zod.
 */
export async function fetchWorkbenchDashboard(rangeQuery: string, signal?: AbortSignal): Promise<WorkbenchDashboard> {
  const raw: unknown = await api.raw(`/api/certificationworkbench/dashboard?${rangeQuery}`, { signal: signal });
  return WorkbenchDashboardSchema.parse(raw);
}

/**
 * Consulta las métricas de cola y estado operativo en tiempo real del Worker.
 * Valida la respuesta contra el esquema estricto Zod.
 */
export async function fetchWorkerQueueMetrics(signal?: AbortSignal): Promise<WorkerQueueMetrics> {
  const raw: unknown = await api.raw('/api/executionqueue/metrics', { signal: signal });
  return WorkerQueueMetricsSchema.parse(raw);
}
