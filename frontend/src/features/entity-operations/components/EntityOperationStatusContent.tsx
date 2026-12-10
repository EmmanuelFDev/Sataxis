import { AlertCircle, CalendarClock, CheckCircle2, CircleDot, Clock3, UserRound } from 'lucide-react';
import type { ExecutionQueueItemDto, ExecutionQueueRetryPlan } from '@/features/worker-operations/api/workerOperations.dto';
import type { AccessChangeTask } from '@/features/access-change-tasks/domain/accessChangeTask.types';
import { getModelChangeStatusPresentation, resolveModelChangeLifecycleStatus, type ModelChangeLifecycleStatus } from '@/features/access-change-tasks/domain/accessChangeTask.presentation';
import { translateStatus } from '@/features/worker-operations/domain/workerOperationPresentation';
import { getDerivedFailureCounts } from '@/features/worker-operations/domain/workerOperationStatus';
import { OperationalDrawerSection } from '@/shared/ui/Drawer';
import { LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';

function statusColor(status: string): PillVariant {
  if (status === 'Completed') return 'emerald';
  if (status === 'Failed') return 'rose';
  if (status === 'Running') return 'blue';
  return 'amber';
}

function resolveStatusPill(
  item: ExecutionQueueItemDto,
  lifecycle: ModelChangeLifecycleStatus | null,
  presentationLabel?: string,
): { label: string; color: PillVariant } {
  if (lifecycle === 'PendingExecution') {
    return {
      label: presentationLabel ?? translateStatus(item.status),
      color: 'blue',
    };
  }
  const { attention: failed, historical } = getDerivedFailureCounts(item.childSummary);
  const active = (item.childSummary?.pending ?? 0) + (item.childSummary?.running ?? 0) + (item.childSummary?.paused ?? 0);
  if (item.status === 'Completed' && failed > 0) {
    return {
      label: failed === 1
        ? 'Completado · 1 trabajo derivado con error'
        : `Completado · ${failed} trabajos derivados con error`,
      color: 'rose',
    };
  }
  if (item.status === 'Completed' && active > 0) {
    return {
      label: active === 1
        ? 'Completado · 1 trabajo derivado en curso'
        : `Completado · ${active} trabajos derivados en curso`,
      color: 'blue',
    };
  }
  if (item.status === 'Completed' && historical > 0) {
    return { label: 'Completado · Con errores históricos', color: 'slate' };
  }
  if (item.status === 'Failed' && item.administrativeClosure) {
    return { label: 'Fallido · Seguimiento cerrado', color: 'slate' };
  }
  return {
    label: presentationLabel ?? translateStatus(item.status),
    color: statusColor(item.status),
  };
}
function resultLabel(item: ExecutionQueueItemDto, lifecycle: ModelChangeLifecycleStatus | null): string {
  if (lifecycle === 'PendingApproval') return 'La solicitud espera las aprobaciones requeridas.';
  if (lifecycle === 'PendingExecution') return item.pauseRequested
    ? 'La solicitud está aprobada; su ejecución está pausada.'
    : 'La solicitud está aprobada y espera su ejecución.';
  const { attention: failed, historical } = getDerivedFailureCounts(item.childSummary);
  if (item.status === 'Completed') {
    return failed > 0
      ? 'El cambio principal se aplicó, pero hay trabajos derivados con error.'
      : historical > 0
        ? 'El cambio principal se aplicó. Se conserva el historial de errores derivados.'
        : 'El cambio principal se aplicó correctamente.';
  }
  if (item.status === 'Running') return 'La operación se encuentra en ejecución.';
  if (item.status === 'Queued') return 'La operación está en cola y todavía no comenzó.';
  if (item.status === 'Failed') return 'La operación no pudo completarse.';
  return translateStatus(item.status);
}

export function EntityOperationStatusContent({ item, task, resource, requestedAt, retryPlan, blockReason }: {
  item: ExecutionQueueItemDto;
  task?: AccessChangeTask | null;
  resource?: string | null;
  requestedAt?: string | null;
  retryPlan?: ExecutionQueueRetryPlan | null;
  blockReason?: string | null;
}) {
  const lifecycle = item.status === 'Paused' && task?.status === 'Paused' ? resolveModelChangeLifecycleStatus(task) : null;
  const presentation = task && lifecycle ? getModelChangeStatusPresentation(task) : null;
  const statusPill = resolveStatusPill(item, lifecycle, presentation?.label);
  const child = item.childSummary;
  const { attention, historical } = getDerivedFailureCounts(child);
  const active = (child?.pending ?? 0) + (child?.running ?? 0) + (child?.paused ?? 0);
  const timestamp = item.finishedAt ?? item.startedAt ?? requestedAt ?? item.availableAt;
  const timestampLabel = item.finishedAt ? 'Finalización' : item.startedAt ? 'Inicio de ejecución' : 'Fecha solicitada';
  const hasIncidents = Boolean(item.administrativeClosure || item.operationalRecovery || attention || active || item.errorMessage || blockReason
    || (retryPlan?.blockedCount ?? 0) > 0);

  return <div className="flex min-w-0 flex-col">
    <OperationalDrawerSection title="Resultado de la operación" defaultOpen>
      {resource && <LinearPropertyRow label="Entidad principal" icon={<UserRound />}>
        {resource}
      </LinearPropertyRow>}
      <LinearPropertyRow label="Estado" icon={<CircleDot />}>
        <Pill variant="slate" size="xs" glowColor={statusPill.color} showIcon>
          {statusPill.label}
        </Pill>
      </LinearPropertyRow>
      <LinearPropertyRow label="Resultado" icon={<CheckCircle2 />} alignTop>
        {resultLabel(item, lifecycle)}
      </LinearPropertyRow>
      <LinearPropertyRow label={timestampLabel} icon={<CalendarClock />}>
        <OperationalDateCell value={timestamp} fallback="-" />
      </LinearPropertyRow>
    </OperationalDrawerSection>

    {child && <OperationalDrawerSection title="Trabajos derivados" defaultOpen>
      <LinearPropertyRow label="Completados" icon={<CheckCircle2 />}>
        {child.completed > 0 ? child.completed : 'Sin trabajos completados'}
      </LinearPropertyRow>
      <LinearPropertyRow label="Requieren atención" icon={<AlertCircle />}>
        {attention > 0 ? attention : 'Sin trabajos que requieran atención'}
      </LinearPropertyRow>
      {historical > 0 && <LinearPropertyRow label="Errores históricos">{historical}</LinearPropertyRow>}
      <LinearPropertyRow label="En curso o pendientes" icon={<Clock3 />}>
        {active > 0 ? active : 'Sin trabajos en curso ni pendientes'}
      </LinearPropertyRow>
    </OperationalDrawerSection>}

    {hasIncidents && <OperationalDrawerSection title="Incidencias y seguimiento" defaultOpen>
      {item.administrativeClosure && <LinearPropertyRow label="Seguimiento" icon={<CheckCircle2 />} alignTop>
        Cerrado administrativamente. Motivo: {item.administrativeClosure.reason}. Se conserva el resultado técnico y sus errores.
      </LinearPropertyRow>}
      {item.operationalRecovery && <LinearPropertyRow label="Operabilidad" icon={<AlertCircle />} alignTop>
        Se permiten nuevos cambios. La recuperación conservó los fallos y la evidencia.
      </LinearPropertyRow>}
      {active > 0 && <LinearPropertyRow label="Trabajos activos" icon={<CircleDot />}>
        {active} operaciones derivadas continúan en curso o pendientes.
      </LinearPropertyRow>}
      {item.errorMessage && <LinearPropertyRow label="Error informado" icon={<AlertCircle />} alignTop>
        {item.errorMessage}
      </LinearPropertyRow>}
      {blockReason && <LinearPropertyRow label="Bloqueo operativo" icon={<AlertCircle />} alignTop>
        {blockReason}
      </LinearPropertyRow>}
      {(retryPlan?.blockedCount ?? 0) > 0 && <LinearPropertyRow label="Fuera del reintento" icon={<AlertCircle />} alignTop>
        <div className="flex flex-col gap-1">
          <span>{retryPlan?.blockedCount} operaciones no son elegibles.</span>
          {retryPlan?.blockReasons.map(reason => <span key={reason} className="text-secondary-color">{reason}</span>)}
        </div>
      </LinearPropertyRow>}
    </OperationalDrawerSection>}
  </div>;
}
