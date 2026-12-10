import { useResourcePermission } from '@/features/auth/AuthContext';
import { accessModelChangeTaskNavigation as modelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ChevronDown } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { DropdownMenu, DropdownMenuTrigger, DropdownMenuContent, DropdownMenuItem } from '@/components/ui/dropdown-menu';
import { LabelAccordion } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { accessRemediationTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { remediationStatusLabel } from '@/features/access-change-tasks/domain/accessRemediationTask.presentation';
import type { EntityId } from '@/shared/entityId';
import type { AccessDeviation, AccessDeviationResolutionAction, ResolveRecipientAccountHandler } from '../domain/accessDeviationTypes';
import { useAccessDeviationTask } from '../hooks/useAccessDeviationTask';
import { canApplyAccessDeviationAction } from '../hooks/useAccessDeviationActionForm';
import { canResolveRecipientAccount, AccessDeviationRecipientResolution } from './AccessDeviationRecipientResolution';
import { AccessDeviationRemediationModal } from './AccessDeviationRemediationModal';
import { AccessDeviationActionForm } from './AccessDeviationActionForm';
import { canRemediateAccessDeviation } from '../domain/canRemediateAccessDeviation';

export const deviationDecisionLabels: Record<AccessDeviationResolutionAction, string> = {
  assign: 'Enviar a revisión', falsepositive: 'Marcar como falso positivo', acceptrisk: 'Aceptar riesgo',
};

export interface AccessDeviationResolutionActionsProps {
  deviation: AccessDeviation;
  disabled?: boolean;
  onOpenChange?: (open: boolean) => void;
  onApplyAction: (deviation: AccessDeviation, action: AccessDeviationResolutionAction, comment: string) => Promise<void>;
  onResolve: ResolveRecipientAccountHandler;
}

export function AccessDeviationResolutionActions({ deviation, disabled = false, onOpenChange,
  onApplyAction, onResolve }: AccessDeviationResolutionActionsProps) {
  const [selection, setSelection] = useState<{ origin: AccessDeviation; action: 'remediate' | 'recipient' | AccessDeviationResolutionAction } | null>(null);
  const [created, setCreated] = useState<{ deviationId: string; taskId: EntityId } | null>(null);
  const query = useAccessDeviationTask(deviation);
  const task = query.data?.task;
  const taskId = created?.deviationId === deviation.id ? created.taskId : task?.id;
  const taskLink = taskId ? accessRemediationTaskNavigation(taskId) : null;
  const blocked = disabled || Boolean(selection) || Boolean(created?.deviationId === deviation.id && task?.id !== created.taskId)
    || query.isError || !query.data?.canStartNewDecision;
  const manageable = canApplyAccessDeviationAction(deviation);
  const canAssignReview = useResourcePermission('AccessDeviation.Assign');
  const canMarkFalsePositive = useResourcePermission('AccessDeviation.MarkFalsePositive');
  const canAcceptRisk = useResourcePermission('AccessDeviation.AcceptRisk');
  const canResolve = useResourcePermission('AccessDeviation.ResolveRecipient');
  const grant = deviation.deviationType === 'MissingRequiredAccess';
  const mayChangeAccess = useResourcePermission(grant ? 'AccessDeviation.Grant' : 'AccessDeviation.Revoke');
  const canRemediate = mayChangeAccess && canRemediateAccessDeviation(deviation);
  const canResolveAccount = canResolve && canResolveRecipientAccount(deviation);
  const decisions: AccessDeviationResolutionAction[] = [];
  if (canAssignReview) decisions.push('assign');
  if (canMarkFalsePositive) decisions.push('falsepositive');
  if (canAcceptRisk) decisions.push('acceptrisk');
  const hasDecision = canRemediate || canResolveAccount || decisions.length > 0;
  const close = () => { setSelection(null); onOpenChange?.(false); };
  const choose = (action: NonNullable<typeof selection>['action']) => {
    setSelection({ origin: deviation, action }); onOpenChange?.(true);
  };
  const linkClass = 'text-xs font-medium text-blue-600 hover:underline';
  const governedOperation = query.data?.governedOperations?.[0];
  const governedTask = query.data?.governedTask;
  return <LabelAccordion title="Resolución del hallazgo" collapsible={false} contentClassName="flex flex-col gap-3">
    {(governedOperation || governedTask) && <div className="flex flex-wrap items-center gap-2">
      {governedOperation && <GovernedOperationStatusPill operation={governedOperation} />}
      {governedTask && <Link to={modelChangeTaskNavigation(governedTask.id).to}
        state={modelChangeTaskNavigation(governedTask.id).state} className={linkClass}>Ver operación pendiente</Link>}
    </div>}
    {taskLink && <div className="flex flex-col gap-1">
      <div className="flex flex-wrap items-center gap-2">
        <p role="status" className="text-sm text-primary-color">{task && task.id === taskId ? remediationStatusLabel(
          ['Queued', 'Scheduled', 'Running', 'Retry', 'Paused'].includes(task.executionQueueStatus) ? task.executionQueueStatus : task.status,
        ) : 'Tarea registrada'}</p>
        <Link to={taskLink.to} state={taskLink.state} className={linkClass}>Ver tarea de remediación</Link>
      </div>
      {task?.accessDeviationId && task.accessDeviationId !== deviation.id && <p className="text-xs text-secondary-color">
        Tarea de una detección anterior del mismo hallazgo. Se conserva su evidencia original.
      </p>}
      {task && query.data?.canStartNewDecision && <p className="text-xs text-secondary-color">
        Puede tomar una nueva decisión. La tarea anterior y su resultado permanecerán en el historial.
      </p>}
    </div>}
    {!query.isPending && !task && !taskId && !query.data?.canStartNewDecision && <p role={query.isError ? 'alert' : 'status'} className="text-sm text-secondary-color">
      {query.isError ? 'No se pudo consultar la tarea. Actualice antes de tomar otra decisión.' : 'El hallazgo tiene una remediación pendiente. Revise sus tareas antes de tomar otra decisión.'}
    </p>}
    {query.isError && <Button variant="outline" className="self-start" onClick={() => void query.refetch()}>Actualizar</Button>}
    {manageable && hasDecision && <>
      <p className="text-xs text-secondary-color">{canRemediate
        ? grant ? 'Falta un acceso requerido. Puede asignarlo con su autorización vigente.' : 'Se detectó un acceso directo no esperado. Puede revocarlo.'
        : 'Revise la evidencia y elija una resolución para este hallazgo.'}</p>
      <div className="flex flex-wrap gap-2">
        {canRemediate && <Button disabled={blocked} onClick={() => choose('remediate')}>{grant ? 'Asignar' : 'Revocar'}</Button>}
        {canResolveAccount && <Button disabled={blocked} onClick={() => choose('recipient')}>Resolver cuenta</Button>}
        {decisions.length > 0 && <DropdownMenu modal={false}>
          <DropdownMenuTrigger asChild><Button variant="outline" disabled={blocked}>Otras acciones<ChevronDown className="size-4" /></Button></DropdownMenuTrigger>
          <DropdownMenuContent align="start">
            {decisions.map(action =>
              <DropdownMenuItem key={action} onSelect={() => choose(action)}>{deviationDecisionLabels[action]}</DropdownMenuItem>)}
          </DropdownMenuContent>
        </DropdownMenu>}
      </div>
    </>}
    {!manageable && <p className="text-xs text-secondary-color">El hallazgo está resuelto. La evidencia y su historial permanecen disponibles.</p>}
    {selection?.action === 'remediate' && <AccessDeviationRemediationModal deviation={selection.origin} onClose={close}
      onCreated={id => { if (id) setCreated({ deviationId: selection.origin.id, taskId: id }); close(); }} />}
    {selection?.action === 'recipient' && <AccessDeviationRecipientResolution deviation={selection.origin}
      onResolve={onResolve} onSuccess={close} onClose={close} />}
    {selection && selection.action !== 'remediate' && selection.action !== 'recipient' && <AccessDeviationActionForm
      deviation={selection.origin} action={selection.action} title={deviationDecisionLabels[selection.action]}
      onSubmit={onApplyAction} onSuccess={close} onClose={close} />}
  </LabelAccordion>;
}
