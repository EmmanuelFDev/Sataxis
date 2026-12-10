import { AlertCircle, CalendarClock, CheckCircle2, CircleDot, Clock3, ShieldCheck, UserRound } from 'lucide-react';
import type { AccessRemediationTask } from '@/features/access-change-tasks/domain/accessRemediationTask.types';
import {
  getRemediationStatusPresentation, parseRemediationResultSummary,
  resolveRemediationOperationalStatus
} from '@/features/access-change-tasks/domain/accessRemediationTask.presentation';
import { OperationalDrawerSection } from '@/shared/ui/Drawer';
import { LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { Pill } from '@/shared/ui/Pill/Pill';
import { AccessSynchronizationPrerequisites } from '@/shared/governed-operations/AccessSynchronizationPrerequisites';

function situation(task: AccessRemediationTask, status: string): string {
  if (task.administrativeClosure) return 'Seguimiento cerrado. Se conserva el fallo original.';
  if (task.status === 'Closed') return 'La tarea se cerró administrativamente. Se conserva el resultado anterior; el cierre no confirma que el acceso se haya aplicado.';
  if (task.isDryRunOnly && ['Executed', 'VerificationPending', 'Verified', 'Completed'].includes(status))
    return 'Esta tarea no acredita cambios en el acceso real.';
  if (status === 'Verified') return 'La operación se completó y su resultado fue verificado.';
  if (task.status === 'Rejected') return 'La solicitud fue rechazada.';
  if (task.status === 'Cancelled') return 'La solicitud fue cancelada.';
  if (status === 'VerificationPending' || status === 'Executed' || status === 'Completed')
    return 'La ejecución terminó; falta verificar el resultado del acceso.';
  if (status === 'Running') return 'La operación se está ejecutando; su resultado todavía no está confirmado.';
  if (status === 'Paused') return 'La ejecución está en pausa.';
  if (status === 'Retry') return 'La ejecución espera un reintento; el resultado todavía no está confirmado.';
  if (status === 'Queued' || status === 'Scheduled') return 'La operación espera su ejecución; el acceso todavía no está confirmado.';
  if (task.status === 'Failed') return 'La operación tiene un fallo pendiente de resolución. Consultar el destino no repite ni cierra la operación.';
  if (task.status === 'PendingApproval' || task.approvalCount < task.requiredApprovalCount)
    return 'La solicitud espera las aprobaciones requeridas antes de ejecutarse.';
  if (task.workerDispatch?.status === 'Blocked' || task.workerDispatch?.status === 'DispatchFailed')
    return 'La ejecución está bloqueada. El motivo se informa a continuación.';
  if (!task.isAutomatic) return 'La operación espera que se registre la ejecución manual y luego se verifique su resultado.';
  if (task.workerDispatch?.status === 'WaitingManual') return 'La operación espera el envío manual al Worker.';
  return 'La solicitud está pendiente de ejecución.';
}

export function AccessRemediationStatusContent({ task, beforeNavigate }: {
  task: AccessRemediationTask;
  beforeNavigate?: () => boolean | Promise<boolean>;
}) {
  const status = task.status === 'Closed' ? 'Closed' : resolveRemediationOperationalStatus(task);
  const presentation = getRemediationStatusPresentation(status);
  const glowColor = { success: 'emerald', warning: 'amber', info: 'blue', danger: 'rose', neutral: 'slate' } as const;
  const result = parseRemediationResultSummary(task.resultSummary);
  const detail = task.errorMessage || task.executionErrorMessage || result.plainText || result.singleMessage;
  const block = task.retryBlockReason || task.queueBlockReason
    || (task.workerDispatch?.status === 'Blocked' || task.workerDispatch?.status === 'DispatchFailed' ? task.workerDispatch.blockReason : null);
  const date = task.verifiedAt ?? task.executedAt ?? task.createdAt;
  const dateLabel = task.verifiedAt ? 'Última verificación' : task.executedAt ? 'Ejecución registrada' : 'Fecha solicitada';
  return <div className="flex min-w-0 flex-col">
    {!task.administrativeClosure && <AccessSynchronizationPrerequisites items={task.synchronizationPrerequisites} beforeNavigate={beforeNavigate} />}
    <OperationalDrawerSection title="Resultado de la operación" defaultOpen>
      {task.person && <LinearPropertyRow label="Identidad" icon={<UserRound />}>{task.person}</LinearPropertyRow>}
      {task.account && <LinearPropertyRow label="Cuenta" icon={<UserRound />}>{task.account}</LinearPropertyRow>}
      {(task.role || task.technicalPermission) && <LinearPropertyRow label="Acceso" icon={<ShieldCheck />} alignTop>
        {[task.application, task.role || task.technicalPermission].filter(Boolean).join(' · ')}
      </LinearPropertyRow>}
      <LinearPropertyRow label="Estado" icon={<CircleDot />}>
        <Pill variant="slate" size="xs" glowColor={glowColor[presentation.variant]} showIcon>{presentation.label}</Pill>
      </LinearPropertyRow>
      <LinearPropertyRow label="Situación" icon={<CheckCircle2 />} alignTop>{situation(task, status)}</LinearPropertyRow>
      {task.administrativeClosure && <LinearPropertyRow label="Motivo del cierre" icon={<CheckCircle2 />} alignTop>{task.administrativeClosure.reason}</LinearPropertyRow>}
      {task.requiredApprovalCount > 0 && <LinearPropertyRow label="Aprobaciones" icon={<ShieldCheck />}>
        {task.approvalCount} de {task.requiredApprovalCount}
      </LinearPropertyRow>}
      <LinearPropertyRow label={dateLabel} icon={<CalendarClock />}><OperationalDateCell value={date} fallback="-" /></LinearPropertyRow>
    </OperationalDrawerSection>
    {(detail || !task.administrativeClosure && block) && <OperationalDrawerSection title={task.status === 'Closed' || task.administrativeClosure ? 'Resultado anterior' : 'Incidencias y seguimiento'} defaultOpen>
      {detail && <LinearPropertyRow label="Resultado informado" icon={<AlertCircle />} alignTop>{detail}</LinearPropertyRow>}
      {block && task.status !== 'Closed' && !task.administrativeClosure && <LinearPropertyRow label="Bloqueo operativo" icon={<AlertCircle />} alignTop>{block}</LinearPropertyRow>}
    </OperationalDrawerSection>}
    {task.observation && <OperationalDrawerSection title="Consulta del estado real" defaultOpen>
      <LinearPropertyRow label="Estado de la consulta" icon={<Clock3 />}>{getRemediationStatusPresentation(task.observation.status).label}</LinearPropertyRow>
      <LinearPropertyRow label="Alcance de la consulta" icon={<CircleDot />} alignTop>
        La consulta no modifica el acceso ni confirma por sí sola el éxito de la operación.
      </LinearPropertyRow>
      {task.observation.errorMessage && <LinearPropertyRow label="Problema de consulta" icon={<AlertCircle />} alignTop>{task.observation.errorMessage}</LinearPropertyRow>}
    </OperationalDrawerSection>}
  </div>;
}
