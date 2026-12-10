import React, { useMemo } from 'react';
import { CircleDot, Layers, Lock, CheckCircle2, AlertTriangle } from 'lucide-react';
import { KpiCountValue, KpiStatusValue, KpiStrip, MiniCircularGauge, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { AccessChangeTask } from '../../../domain/accessChangeTask.types';
import {
  getAccessChangeTaskEffectiveProgress,
  getModelChangeStatusPresentation,
} from '../../../domain/accessChangeTask.presentation';

export interface AccessChangeTaskStatsProps {
  task: AccessChangeTask;
  bordered?: boolean;
  showIcons?: boolean;
  className?: string;
}

export const AccessChangeTaskStats: React.FC<AccessChangeTaskStatsProps> = ({
  task,
  bordered = true,
  showIcons = false,
  className = '',
}) => {
  const items = useMemo<KpiMetricItem[]>(() => {
    const statusMeta = getModelChangeStatusPresentation(task);
    const effectiveProgress = getAccessChangeTaskEffectiveProgress(task);
    const pct = effectiveProgress.percent;
    const { approvalRequirements, parsedResult } = task;
    const approvalCount = approvalRequirements.length
      ? approvalRequirements.reduce((total, flow) => total + flow.approvalCount, 0)
      : parsedResult.approvalCount;
    const requiredApprovalCount = approvalRequirements.length
      ? approvalRequirements.reduce((total, flow) => total + flow.requiredApprovalCount, 0)
      : parsedResult.requiredApprovalCount;
    const hasApprovals = requiredApprovalCount > 0;
    const affectedPersons = task.status === 'Completed'
      ? task.parsedResult.reconciledPersons ?? task.parsedResult.applied ?? task.parsedPayload.affectedPersons
      : task.parsedPayload.affectedPersons;
    const hasBlocker = Boolean(task.waitingForExecutionQueueItemId || task.waitingForResource);
    const childSummary = task.childSummary;
    const failedDescendants = effectiveProgress.failedDerived;
    const historicalFailures = childSummary?.historicalFailed ?? 0;
    const activeDescendants = effectiveProgress.activeDerived;
    const finishedDescendants = childSummary
      ? childSummary.completed + childSummary.failed + childSummary.rejected + childSummary.cancelled
      : 0;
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
              ? 'Puede revisar cada causa en la pestaña Errores.'
              : 'No quedan acciones pendientes sobre los trabajos derivados.',
        meta: `${childSummary.total} trabajos derivados`,
      },
    ] : undefined;

    const metrics: KpiMetricItem[] = [
      // 1. Estado
      {
        id: 'detail-status',
        label: 'ESTADO',
        icon: showIcons ? <CircleDot className="size-3" /> : undefined,
        value: (
          <KpiStatusValue
            label={statusMeta.baseLabel ?? statusMeta.label}
            qualifier={statusMeta.qualifier}
          />
        ),
        tooltipTitle: 'Estado de la tarea',
        tooltipDescription: `Estado del cambio de modelo: ${statusMeta.label}`,
      },
      // 2. Progreso
      {
        id: 'detail-progress',
        label: 'PROGRESO',
        icon: showIcons ? (
          <MiniCircularGauge
            value={pct}
            size={13}
            strokeWidth={4.5}
            colorClass={
              activeDescendants > 0
                ? 'stroke-primary'
                : failedDescendants > 0
                ? 'stroke-rose-500'
                : task.status === 'Completed'
                ? 'stroke-emerald-500'
                : task.status === 'Failed'
                ? 'stroke-rose-500'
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
        tooltipTitle: progressTooltipPages ? undefined : 'Progreso de la tarea',
        tooltipDescription: progressTooltipPages
          ? undefined
          : `${effectiveProgress.current} de ${effectiveProgress.total} unidades procesadas.`,
      },
      // 3. Aprobación
      {
        id: 'detail-approval',
        label: 'APROBACIÓN',
        icon: showIcons ? <CheckCircle2 className="size-3" /> : undefined,
        value: hasApprovals ? (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {approvalCount}
            </span>
            <span className="text-xs text-secondary-color">
              de {requiredApprovalCount} requeridas
            </span>
          </div>
        ) : (
          <span className="text-xs text-secondary-color">No requerida</span>
        ),
      },
      // 4. Población inicial o efectivamente procesada
      {
        id: 'detail-impact',
        label: task.status === 'Completed' ? 'PROCESADAS' : 'ALCANCE INICIAL',
        icon: showIcons ? <Layers className="size-3" /> : undefined,
        value: <KpiCountValue count={affectedPersons} copy={{ zero: 'identidades afectadas', singular: 'identidad afectada', plural: 'identidades afectadas' }} />,
      },
    ];
    if (hasBlocker) {
      metrics.push({
        id: 'detail-dependencies',
        label: 'DEPENDENCIAS',
        icon: showIcons ? <Lock className="size-3" /> : undefined,
        value: (
          <span className="text-xs font-semibold text-amber-600 dark:text-amber-400">
            Bloqueada en espera
          </span>
        ),
      });
    }
    if (childSummary?.total && activeDescendants > 0) {
      metrics.push({
        id: 'detail-derived-work',
        label: 'TRABAJOS DERIVADOS',
        icon: showIcons ? <AlertTriangle className="size-3" /> : undefined,
        value: (
          <div className="flex items-baseline gap-1">
            <span className="text-sm font-bold text-primary-color">
              {activeDescendants > 0
                ? `${activeDescendants} en curso`
                : `${childSummary.completed}/${childSummary.total} correctos`}
            </span>
            {activeDescendants > 0 && finishedDescendants > 0 && (
              <span className="text-xs text-secondary-color">
                · {finishedDescendants} finalizados
              </span>
            )}
          </div>
        ),
        tooltipTitle: 'Trabajos derivados',
        tooltipDescription: activeDescendants > 0
          ? `${childSummary.pending} pendientes, ${childSummary.running} en ejecución y ${childSummary.paused} pausados.`
          : failedDescendants > 0
            ? `${childSummary.completed} correctos y ${failedDescendants} con error.`
            : `${childSummary.completed} trabajos terminaron correctamente.`,
      });
    }
    return metrics;
  }, [task, showIcons]);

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
