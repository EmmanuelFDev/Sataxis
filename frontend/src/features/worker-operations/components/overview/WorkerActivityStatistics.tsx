import { AdaptiveGrid } from '@/shared/ui/AdaptiveGrid';
import { DashboardCard, DistributionProgressCard, type DistributionSegment } from '@/shared/ui/Dashboard';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import {
  AlertCircle,
  CheckCircle2,
  Clock,
  Layers,
  RotateCcw,
  XCircle,
} from 'lucide-react';
import React, { useMemo } from 'react';
import type { WorkerQueueMetrics } from '../../domain/workerOperation.types';
import { aggregateQueueDistribution, calculateActivityStats } from '../../domain/workerOperationMetrics';
import { translateQueueName, translateStatus } from '../../domain/workerOperationPresentation';

export interface WorkerActivityStatisticsProps {
  metrics: WorkerQueueMetrics | null;
  isLoading?: boolean;
  className?: string;
}

const STATUS_COLOR_MAP: Record<string, string> = {
  Completed: 'bg-emerald-500',
  Running: 'bg-blue-500',
  Queued: 'bg-zinc-400 dark:bg-zinc-500',
  Retry: 'bg-blue-500',
  Paused: 'bg-amber-400',
  Failed: 'bg-rose-500',
  Cancelled: 'bg-zinc-500 dark:bg-zinc-600',
  Rejected: 'bg-rose-400',
  Scheduled: 'bg-indigo-400',
};
const QUEUE_PALETTE = [
  'bg-blue-500',
  'bg-emerald-500',
  'bg-violet-500',
  'bg-amber-500',
  'bg-cyan-500',
  'bg-indigo-500',
  'bg-pink-500',
  'bg-teal-500',
  'bg-rose-500',
  'bg-orange-500',
];

export const WorkerActivityStatistics: React.FC<WorkerActivityStatisticsProps> = ({
  metrics,
  className = '',
}) => {
  const stats = useMemo(() => calculateActivityStats(metrics), [metrics]);

  const statusItems = useMemo<DistributionSegment[]>(() => {
    if (!metrics?.byStatus || !Array.isArray(metrics.byStatus)) return [];
    return metrics.byStatus
      .filter((item) => (item.count || 0) > 0)
      .map((item) => ({
        id: item.status,
        label: translateStatus(item.status),
        value: item.count,
        colorClassName: STATUS_COLOR_MAP[item.status] || 'bg-zinc-400',
      }))
      .sort((a, b) => b.value - a.value);
  }, [metrics?.byStatus]);

  const totalStatusCount = useMemo(() => {
    return statusItems.reduce((acc, curr) => acc + curr.value, 0);
  }, [statusItems]);

  const queueItems = useMemo<DistributionSegment[]>(() => {
    if (!metrics?.byQueue || !Array.isArray(metrics.byQueue)) return [];
    const dist = aggregateQueueDistribution(metrics.byQueue);
    return dist
      .filter((q) => q.count > 0)
      .map((q, idx) => ({
        id: q.id,
        label: q.queueTranslated || translateQueueName(q.queueName),
        value: q.count,
        colorClassName: QUEUE_PALETTE[idx % QUEUE_PALETTE.length],
      }));
  }, [metrics?.byQueue]);

  const totalQueueCount = useMemo(() => {
    return queueItems.reduce((acc, curr) => acc + curr.value, 0);
  }, [queueItems]);

  return (
    <div className={`space-y-6 ${className}`}>
      {/* Grilla superior: Actividad del día al lado de Trabajos por cola */}
      <div className="px-4 pt-4">
        <AdaptiveGrid
          cols={{ base: 1, md: 2 }}
          breakpoints={{ md: 660 }}
          gap="gap-x-10 gap-y-6"
          className="items-start"
        >
          {/* Columna Izquierda: Actividad del día */}
          <LabelAccordion
            title="Actividad del día"
            defaultOpen
          >
            <LinearPropertyRow
              label="Completados hoy"
              icon={<CheckCircle2 className="w-3.5 h-3.5" />}
              tooltip="Cantidad de ejecuciones concluidas con éxito durante la jornada."
            >
              <span>{stats.completedToday.toLocaleString('es-AR')} exitosos</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Fallidos hoy"
              icon={<AlertCircle className="w-3.5 h-3.5" />}
              tooltip="Cantidad de ejecuciones terminadas con error en el día."
            >
              <span>{stats.failedToday.toLocaleString('es-AR')} con error</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Cancelados hoy"
              icon={<XCircle className="w-3.5 h-3.5" />}
              tooltip="Trabajos abortados o cancelados manualmente hoy."
            >
              <span>{stats.cancelledToday.toLocaleString('es-AR')} cancelados</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Reintentos hoy"
              icon={<RotateCcw className="w-3.5 h-3.5" />}
              tooltip="Reintentos automáticos o manuales procesados durante la jornada."
            >
              <span>{stats.retry.toLocaleString('es-AR')} reintentos</span>
            </LinearPropertyRow>

            <LinearPropertyRow
              label="Duración promedio"
              icon={<Clock className="w-3.5 h-3.5" />}
              tooltip="Tiempo promedio empleado por trabajo procesado con éxito."
            >
              <span>{stats.averageDurationFormatted}</span>
            </LinearPropertyRow>
          </LabelAccordion>

          {/* Columna Derecha: Trabajos por cola */}
          <LabelAccordion
            title={`Trabajos por cola de procesamiento (${totalQueueCount.toLocaleString('es-AR')})`}
            defaultOpen
          >
            {queueItems.length > 0 ? (
              <div className="space-y-0.5">
                {queueItems.map((item) => {
                  const pct = totalQueueCount > 0 ? Math.round((item.value / totalQueueCount) * 100) : 0;
                  return (
                    <LinearPropertyRow
                      key={item.id}
                      label={item.label}
                      icon={<Layers className="w-3.5 h-3.5" />}
                    >
                      <span>
                        {item.value.toLocaleString('es-AR')}{' '}
                        <span className="text-secondary-color font-normal">({pct}%)</span>
                      </span>
                    </LinearPropertyRow>
                  );
                })}
              </div>
            ) : (
              <p className="text-xs text-secondary-color italic py-1">
                Sin trabajos registrados en cola.
              </p>
            )}
          </LabelAccordion>
        </AdaptiveGrid>
      </div>

      {/* Debajo: Gráfico de Trabajos por estado */}
      <div className="px-4">
        <DashboardCard className="border border-soft bg-background-muted/30 p-4 w-full max-w-2xl">
          <DistributionProgressCard
            title="Trabajos por estado"
            description="Distribución global según estado de ejecución"
            total={totalStatusCount.toLocaleString('es-AR')}
            items={statusItems}
            layout="list"
          />
        </DashboardCard>
      </div>
    </div>
  );
};
