import React, { useMemo } from 'react';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { WorkerExecutiveKpis } from '../../domain/workerOperation.types';

export interface WorkerOperationsKpisProps {
  kpis: WorkerExecutiveKpis;
  isLoading?: boolean;
  onSelectRunning?: () => void;
  className?: string;
}

export const WorkerOperationsKpis: React.FC<WorkerOperationsKpisProps> = ({
  kpis,
  isLoading = false,
  onSelectRunning,
  className = '',
}) => {
  const items = useMemo<KpiMetricItem[]>(() => {
    return [
      {
        id: 'processing-status',
        label: 'ESTADO DEL PROCESAMIENTO',
        value: (
          <KpiCountValue
            count={kpis.workersOnline}
            copy={{
              zero: 'workers en línea',
              singular: kpis.isPaused ? 'worker pausado' : 'worker activo',
              plural: kpis.isPaused ? 'workers pausados' : 'workers activos',
            }}
          />
        ),
        tooltipTitle: 'Estado global de procesamiento',
        tooltipDescription:
          'Indica si la cola de workers está activa o pausada administrativamente.',
      },
      {
        id: 'pending-jobs',
        label: 'PENDIENTES',
        value: <KpiCountValue count={kpis.pendingCount} copy={{ zero: 'trabajos en espera', singular: 'trabajo en espera', plural: 'trabajos en espera' }} />,
        tooltipTitle: 'Trabajos pendientes',
        tooltipDescription:
          'Trabajos que aún no han alcanzado un estado terminal y esperan ser atendidos.',
      },
      {
        id: 'running-jobs',
        label: 'EJECUCIONES ACTIVAS',
        value: <KpiCountValue count={kpis.runningCount} copy={{ zero: 'trabajos en ejecución', singular: 'trabajo en ejecución', plural: 'trabajos en ejecución' }} />,
        onClick: onSelectRunning,
        className: onSelectRunning ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
        tooltipTitle: 'Trabajos en ejecución',
        tooltipDescription:
          'Trabajos reservados o ejecutándose activamente en workers. Haga click para filtrar la cola.',
      },
      {
        id: 'failed-today',
        label: 'FALLIDOS',
        value: <KpiCountValue count={kpis.failedTodayCount} copy={{ zero: 'trabajos fallidos hoy', singular: 'trabajo fallido hoy', plural: 'trabajos fallidos hoy' }} positiveClassName="text-rose-500" />,
        tooltipTitle: 'Trabajos fallidos hoy',
        tooltipDescription:
          'Trabajos que han finalizado en estado de error o fallo en la jornada.',
      },
      {
        id: 'retries-today',
        label: 'REINTENTOS',
        value: <KpiCountValue count={kpis.retryCount} copy={{ zero: 'reintentos hoy', singular: 'reintento hoy', plural: 'reintentos hoy' }} />,
        tooltipTitle: 'Reintentos de trabajos hoy',
        tooltipDescription:
          'Cantidad de reintentos y reencolados ejecutados en la jornada.',
      },
    ];
  }, [kpis, onSelectRunning]);

  return (
    <div className={`w-full ${className}`}>
      <KpiStrip items={items} isLoading={isLoading} />
    </div>
  );
};
