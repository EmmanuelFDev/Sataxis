import { KpiStatusValue, KpiStrip, MiniCircularGauge, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import { AlertTriangle, CheckCircle2, CircleDot, Layers, Lock, RotateCcw } from 'lucide-react';
import React, { useMemo } from 'react';
import type { ExecutionQueueBlockerReferenceDto } from '../../api/workerOperations.dto';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import {
  getOperationalEffectiveProgress,
  getWorkerEffectiveStatusMeta,
} from '../../domain/workerOperationStatus';

export interface WorkerOperationStatsProps {
  item: WorkerQueueItem;
  bordered?: boolean;
  showIcons?: boolean;
  className?: string;
}

export const WorkerOperationStats: React.FC<WorkerOperationStatsProps> = ({
  item,
  bordered = true,
  showIcons = false,
  className = '',
}) => {
  const items = useMemo<KpiMetricItem[]>(() => {
    const effectiveProgress = getOperationalEffectiveProgress(item);
    const pct = effectiveProgress.percent;
    const childSummary = item.childSummary;
    const hasChildren = (childSummary?.total ?? 0) > 0;
    const activeDescendants = effectiveProgress.activeDerived;
    const failedDescendants = effectiveProgress.failedDerived;
    const historicalFailures = childSummary?.historicalFailed ?? 0;
    const finishedDescendants = childSummary
      ? childSummary.completed + childSummary.failed + childSummary.rejected + childSummary.cancelled
      : 0;
    const directDependents = item.blockingChain?.reduce(
      (max: number, b: ExecutionQueueBlockerReferenceDto) => Math.max(max, b.directDependentCount || 0),
      0
    ) ?? 0;
    const statusMeta = getWorkerEffectiveStatusMeta(item);
    const progressTooltipPages = effectiveProgress.usesDerivedWork && childSummary ? [
      {
        icon: activeDescendants > 0
          ? <CircleDot className="size-4" />
          : <CheckCircle2 className="size-4" />,
        eyebrow: 'Estado actual',
        title: activeDescendants > 0
          ? `${finishedDescendants} de ${childSummary.total} trabajos finalizaron`
          : 'Todos los trabajos derivados finalizaron',
        subtitle: activeDescendants > 0
          ? `${activeDescendants} continúan en curso: ${childSummary.pending} pendientes, ${childSummary.running} en ejecución y ${childSummary.paused} pausados.`
          : failedDescendants > 0
            ? `${failedDescendants} ${failedDescendants === 1 ? 'trabajo requiere' : 'trabajos requieren'} atención.`
            : 'No quedan errores derivados que requieran atención.',
        meta: `${effectiveProgress.percent}% completado`,
      },
      {
        icon: failedDescendants > 0
          ? <AlertTriangle className="size-4" />
          : <CheckCircle2 className="size-4" />,
        eyebrow: activeDescendants > 0 ? 'Resultado acumulado' : 'Resultado final',
        title: [
          `${childSummary.completed} correctos`,
          failedDescendants > 0 ? `${failedDescendants} requieren atención` : null,
          historicalFailures > 0 ? `${historicalFailures} en el historial de errores` : null,
        ].filter(Boolean).join(' · '),
        subtitle: activeDescendants > 0
          ? 'El resultado definitivo se actualizará cuando terminen los trabajos en curso.'
          : childSummary.cancelled > 0
            ? `${childSummary.cancelled} ${childSummary.cancelled === 1 ? 'trabajo fue cancelado' : 'trabajos fueron cancelados'}.`
            : failedDescendants > 0
              ? 'Puede revisar cada trabajo derivado en la pestaña Flujo y dependencias.'
              : 'No quedan acciones pendientes sobre los trabajos derivados.',
        meta: `${childSummary.total} trabajos derivados`,
      },
    ] : undefined;

    const statusItem: KpiMetricItem = {
      id: 'detail-status',
      label: 'ESTADO',
      icon: showIcons ? <CircleDot className="size-3" /> : undefined,
      value: (
        <KpiStatusValue
          label={statusMeta.baseLabel ?? statusMeta.label}
          qualifier={statusMeta.qualifier}
        />
      ),
      tooltipTitle: 'Estado de ejecución',
      tooltipDescription: `Estado del trabajo: ${statusMeta.label}`,
    };

    return [
      statusItem,
      {
        id: 'detail-progress',
        label: 'PROGRESO',
        icon: showIcons ? (
          <MiniCircularGauge
            value={pct}
            size={13}
            strokeWidth={4.5}
            colorClass={
              effectiveProgress.visualStatus === 'Failed' || effectiveProgress.visualStatus === 'Rejected'
                ? 'stroke-rose-500'
                : effectiveProgress.visualStatus === 'Completed'
                  ? 'stroke-emerald-500'
                  : 'stroke-primary'
            }
          />
        ) : undefined,
        value: (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {Math.round(pct)}%
            </span>
            {effectiveProgress.total > 0 && (
              <span className="text-xs text-secondary-color">
                ({effectiveProgress.current}/{effectiveProgress.total})
              </span>
            )}
          </div>
        ),
        tooltipPages: progressTooltipPages,
        tooltipTitle: progressTooltipPages ? undefined : 'Progreso de la ejecución',
        tooltipDescription: progressTooltipPages
          ? undefined
          : `${effectiveProgress.current} de ${effectiveProgress.total} unidades procesadas.`,
      },
      {
        id: 'detail-attempts',
        label: 'INTENTOS',
        icon: showIcons ? <RotateCcw className="size-3" /> : undefined,
        value: (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {item.attempts}
            </span>
            <span className="text-xs text-secondary-color">
              de {item.maxAttempts} máx.
            </span>
          </div>
        ),
      },
      {
        id: 'detail-children',
        label: 'TRABAJOS DERIVADOS',
        icon: showIcons ? <Layers className="size-3" /> : undefined,
        value: hasChildren ? (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {childSummary?.completed ?? 0} de {childSummary?.total ?? 0}
            </span>
            <span className="text-xs text-secondary-color">
              {failedDescendants > 0
                ? `· ${failedDescendants} ${failedDescendants === 1 ? 'fallido' : 'fallidos'}`
                : 'completados'}
            </span>
          </div>
        ) : (
          <span className="text-xs text-secondary-color">Sin hijos</span>
        ),
      },
      {
        id: 'detail-dependents',
        label: 'DEPENDIENTES',
        icon: showIcons ? <Lock className="size-3" /> : undefined,
        value: directDependents > 0 ? (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {directDependents}
            </span>
            <span className="text-xs text-secondary-color">
              encontrados
            </span>
          </div>
        ) : (
          <span className="text-xs text-secondary-color">Sin dependientes</span>
        ),
      },
    ];
  }, [item, showIcons]);

  return (
    <div className={`w-full py-1 ${className}`}>
      <KpiStrip
        items={items}
        gap={bordered ? 'gap-2.5 sm:gap-3' : 'gap-8 sm:gap-10'}
        bordered={bordered}
        itemClassName="min-h-[52px]"
      />
    </div>
  );
};
