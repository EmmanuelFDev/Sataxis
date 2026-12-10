import React, { useMemo } from 'react';
import { KpiCountValue, KpiStrip, type KpiMetricItem } from '@/shared/ui/KpiStrip';
import type { AccessChangeOperationalTotals } from '../../domain/accessChangeTask.types';
import type { AccessRemediationTotals } from '../../domain/accessRemediationTask.types';

export interface AccessChangeTasksKpisProps {
  view: 'model' | 'access';
  modelTotals?: AccessChangeOperationalTotals;
  remediationTotals?: AccessRemediationTotals;
  isLoading?: boolean;
  onFilterModelStatus?: (status: string) => void;
  onFilterRemediationStatus?: (status: string) => void;
  className?: string;
}

export const AccessChangeTasksKpis: React.FC<AccessChangeTasksKpisProps> = ({
  view,
  modelTotals = { total: 0, initialScopeImpacts: 0, pendingApproval: 0, approvedReady: 0, runningOrFailed: 0 },
  remediationTotals = { persons: 0, pending: 0, approved: 0, scheduled: 0, failed: 0, verified: 0 },
  isLoading = false,
  onFilterModelStatus,
  onFilterRemediationStatus,
  className = '',
}) => {
  const items = useMemo<KpiMetricItem[]>(() => {
    if (view === 'model') {
      return [
        {
          id: 'model-total',
          label: 'TOTAL',
          value: <KpiCountValue count={modelTotals.total} copy={{ zero: 'tareas', singular: 'tarea', plural: 'tareas' }} />,
          onClick: onFilterModelStatus ? () => onFilterModelStatus('') : undefined,
          className: onFilterModelStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
          tooltipTitle: 'Total de tareas',
          tooltipDescription: 'Cantidad de tareas bajo el filtro activo.',
        },
        {
          id: 'model-impacts',
          label: 'IMPACTOS INICIALES',
          value: <KpiCountValue count={modelTotals.initialScopeImpacts} copy={{ zero: 'afectaciones', singular: 'afectación', plural: 'afectaciones' }} />,
          tooltipTitle: 'Afectaciones iniciales acumuladas',
          tooltipDescription:
            'Suma del alcance inicial de las tareas bajo el filtro. Una misma Identidad puede contarse más de una vez.',
        },
        {
          id: 'model-pending',
          label: 'PENDIENTES DE APROBACIÓN',
          value: <KpiCountValue count={modelTotals.pendingApproval} copy={{ zero: 'tareas en espera', singular: 'tarea en espera', plural: 'tareas en espera' }} positiveClassName="text-amber-500" />,
          onClick: onFilterModelStatus ? () => onFilterModelStatus('PendingApproval') : undefined,
          className: onFilterModelStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
          tooltipTitle: 'Tareas pendientes de aprobación',
          tooltipDescription: 'Tareas que esperan la decisión de un aprobador.',
        },
        {
          id: 'model-approved',
          label: 'APROBADOS / LISTOS',
          value: <KpiCountValue count={modelTotals.approvedReady} copy={{ zero: 'tareas listas', singular: 'tarea lista', plural: 'tareas listas' }} />,
          onClick: onFilterModelStatus
            ? () => onFilterModelStatus('PendingExecution,Scheduled,Queued')
            : undefined,
          className: onFilterModelStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
          tooltipTitle: 'Tareas aprobadas o listas',
          tooltipDescription: 'Propuestas aprobadas, programadas o listas para despacharse.',
        },
        {
          id: 'model-running-failed',
          label: 'EN EJECUCIÓN O FALLIDOS',
          value: <KpiCountValue count={modelTotals.runningOrFailed} copy={{ zero: 'tareas activas ni fallidas', singular: 'tarea activa o fallida', plural: 'tareas activas o fallidas' }} positiveClassName="text-rose-500" />,
          onClick: onFilterModelStatus ? () => onFilterModelStatus('Running,Failed,Retry') : undefined,
          className: onFilterModelStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
          tooltipTitle: 'Tareas en ejecución o con fallo',
          tooltipDescription: 'Trabajos que están ejecutándose en el Worker o finalizaron con error.',
        },
      ];
    }

    // view === 'access'
    const totalAccess =
      remediationTotals.pending +
      remediationTotals.approved +
      remediationTotals.scheduled +
      remediationTotals.failed +
      remediationTotals.verified;

    return [
      {
        id: 'remediation-total',
        label: 'TOTAL',
        value: <KpiCountValue count={totalAccess} copy={{ zero: 'operaciones', singular: 'operación', plural: 'operaciones' }} />,
        onClick: onFilterRemediationStatus ? () => onFilterRemediationStatus('') : undefined,
        className: onFilterRemediationStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
        tooltipTitle: 'Total de operaciones de acceso',
        tooltipDescription: 'Operaciones de remediación gobernada bajo el filtro activo.',
      },
      {
        id: 'remediation-persons',
        label: 'PERSONAS AFECTADAS',
        value: <KpiCountValue count={remediationTotals.persons} copy={{ zero: 'identidades afectadas', singular: 'identidad afectada', plural: 'identidades afectadas' }} />,
        tooltipTitle: 'Identidades alcanzadas',
        tooltipDescription: 'Cantidad de identidades únicas asociadas a las operaciones filtradas.',
      },
      {
        id: 'remediation-pending',
        label: 'PENDIENTES DE APROBACIÓN',
        value: <KpiCountValue count={remediationTotals.pending} copy={{ zero: 'operaciones en espera', singular: 'operación en espera', plural: 'operaciones en espera' }} positiveClassName="text-amber-500" />,
        onClick: onFilterRemediationStatus
          ? () => onFilterRemediationStatus('PendingApproval,Created')
          : undefined,
        className: onFilterRemediationStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
        tooltipTitle: 'Operaciones pendientes de aprobación',
        tooltipDescription: 'Operaciones solicitadas que esperan aprobación o despacho.',
      },
      {
        id: 'remediation-scheduled',
        label: 'PROGRAMADAS',
        value: <KpiCountValue count={remediationTotals.scheduled} copy={{ zero: 'operaciones programadas', singular: 'operación programada', plural: 'operaciones programadas' }} />,
        onClick: onFilterRemediationStatus
          ? () => onFilterRemediationStatus('PendingExecution,Running,Executed,VerificationPending')
          : undefined,
        className: onFilterRemediationStatus ? 'cursor-pointer hover:bg-muted/40  transition-colors' : undefined,
        tooltipTitle: 'Operaciones programadas',
        tooltipDescription: 'Operaciones en cola esperando su turno de ejecución en el Worker o verificación.',
      },
      {
        id: 'remediation-failed',
        label: 'FALLIDAS',
        value: <KpiCountValue count={remediationTotals.failed} copy={{ zero: 'operaciones fallidas', singular: 'operación fallida', plural: 'operaciones fallidas' }} positiveClassName="text-rose-500" />,
        onClick: onFilterRemediationStatus
          ? () => onFilterRemediationStatus('Failed')
          : undefined,
        className: onFilterRemediationStatus ? 'cursor-pointer hover:bg-muted/40 transition-colors' : undefined,
        tooltipTitle: 'Operaciones fallidas',
        tooltipDescription: 'Operaciones que registraron error en su ejecución.',
      },
    ];
  }, [view, modelTotals, remediationTotals, onFilterModelStatus, onFilterRemediationStatus]);

  return (
    <div className={`w-full ${className}`}>
      <KpiStrip items={items} isLoading={isLoading} />
    </div>
  );
};
