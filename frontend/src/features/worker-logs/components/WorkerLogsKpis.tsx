import { useMemo } from 'react';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { WorkerLogPageCounters } from '../domain/workerLog.types';

export interface WorkerLogsKpisProps {
  total: number;
  counters: WorkerLogPageCounters;
  workersOnline?: number;
  isLoading?: boolean;
}

export function WorkerLogsKpis({
  total,
  counters,
  workersOnline,
  isLoading = false,
}: WorkerLogsKpisProps) {
  const items = useMemo<KpiMetricItem[]>(() => [
    {
      id: 'events',
      label: 'EVENTOS ENCONTRADOS',
      value: <KpiCountValue count={total} copy={{ zero: 'eventos según filtros', singular: 'evento según filtros', plural: 'eventos según filtros' }} />,
      tooltipTitle: 'Eventos encontrados',
      tooltipDescription: 'Cantidad total de eventos que cumplen los filtros actuales, no sólo los visibles en esta página.',
    },
    {
      id: 'errors',
      label: 'ERRORES EN PÁGINA',
      value: <KpiCountValue count={counters.error} copy={{ zero: 'errores en página', singular: 'error que requiere revisión', plural: 'errores que requieren revisión' }} positiveClassName="text-rose-500" />,
      tooltipTitle: 'Errores visibles',
      tooltipDescription: 'Eventos de error o críticos incluidos en la página actual.',
    },
    {
      id: 'warnings',
      label: 'ADVERTENCIAS EN PÁGINA',
      value: <KpiCountValue count={counters.warning} copy={{ zero: 'advertencias en página', singular: 'advertencia recuperable', plural: 'advertencias recuperables' }} positiveClassName="text-amber-500" />,
      tooltipTitle: 'Advertencias visibles',
      tooltipDescription: 'Situaciones recuperables incluidas en la página actual.',
    },
    {
      id: 'information',
      label: 'INFORMACIÓN EN PÁGINA',
      value: <KpiCountValue count={counters.information} copy={{ zero: 'eventos informativos en página', singular: 'evento informativo', plural: 'eventos informativos' }} />,
      tooltipTitle: 'Actividad informativa visible',
      tooltipDescription: 'Eventos informativos, de depuración o traza incluidos en la página actual.',
    },
    {
      id: 'workers',
      label: 'WORKERS ACTIVOS',
      value: <KpiCountValue count={workersOnline} copy={{ zero: 'workers en línea', singular: 'worker en línea', plural: 'workers en línea', unavailable: 'sin información' }} />,
      tooltipTitle: 'Workers activos',
      tooltipDescription: 'Instancias del servicio Worker informadas como disponibles por el monitor de colas.',
    },
  ], [counters, total, workersOnline]);

  return <KpiStrip items={items} isLoading={isLoading} skeletonCount={5} />;
}
