import { z } from 'zod';
import { governedModelTaskFeedback } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { AccessApprovalPolicy } from './accessApprovalPolicyTypes';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';

type UnknownRecord = Record<string, unknown>;

function recordOf(value: unknown): UnknownRecord | null {
  return value !== null && typeof value === 'object' ? value as UnknownRecord : null;
}

function textOf(source: UnknownRecord | null, camelCase: string, pascalCase: string) {
  return String(source?.[camelCase] ?? source?.[pascalCase] ?? '').trim();
}

export function actionExecutionPolicyDecision(
  policy: AccessApprovalPolicy | undefined,
  entityType: string,
  operationType: string,
) {
  const configured = policy?.actionPolicies.find(item =>
    item.entityType === entityType && item.operationType === operationType,
  );
  const mode = configured?.mode ?? 'Governed';
  const requiredApprovalCount = Math.max(0, configured?.requiredApprovalCount ?? 0);

  return {
    mode,
    requiredApprovalCount,
    isGoverned: mode === 'Governed',
    requiresApproval: mode === 'Governed' && requiredApprovalCount > 0,
  } as const;
}

export function actionExecutionDeleteConfirmation(
  decision: ReturnType<typeof actionExecutionPolicyDecision>,
  target: string,
  impact = '',
) {
  const impactSuffix = impact.trim() ? ` ${impact.trim()}` : '';
  if (!decision.isGoverned) {
    return {
      message: `¿Eliminar lógicamente ${target} de inmediato?${impactSuffix}`,
      confirmLabel: 'Eliminar',
    };
  }
  if (decision.requiresApproval) {
    const approvalLabel = decision.requiredApprovalCount === 1
      ? '1 aprobación'
      : `${decision.requiredApprovalCount} aprobaciones`;
    return {
      message: `¿Eliminar lógicamente ${target}? Requiere ${approvalLabel}. La entidad seguirá disponible hasta que se aplique el cambio.${impactSuffix}`,
      confirmLabel: 'Eliminar',
    };
  }
  return {
    message: `¿Eliminar lógicamente ${target} sin aprobación?${impactSuffix}`,
    confirmLabel: 'Eliminar',
  };
}

const directDeletion = z.object({
  id: z.string().min(1),
  executor: z.literal('Api'),
  applicationStatus: z.enum(['Applied', 'Failed', 'PendingApproval', 'PendingReason', 'Accepted', 'Withdrawn', 'Rejected']),
  approvalStatus: z.enum(['NotRequired', 'Pending', 'Approved', 'Rejected']).optional(),
});

export function governedDeleteResultFeedback(result: unknown, target: string) {
  const local = directDeletion.safeParse(result);
  if (local.success) {
    const task = local.data;
    return {
      message: task.applicationStatus === 'Applied' ? `${target} fue eliminado lógicamente.` : governedModelTaskFeedback(task),
      taskId: task.id,
      taskNavigation: accessModelChangeTaskNavigation(task.id),
    };
  }
  const response = recordOf(result);
  const deleted = response?.deleted === true || response?.Deleted === true;
  if (deleted) {
    return {
      message: `${target} fue eliminado lógicamente.`,
      taskId: null,
      taskNavigation: null,
    };
  }

  const dispatch = recordOf(response?.workerDispatch ?? response?.WorkerDispatch);
  const mode = textOf(dispatch, 'mode', 'Mode');
  const status = textOf(dispatch, 'status', 'Status');
  const blockReason = textOf(dispatch, 'blockReason', 'BlockReason');
  const taskId = textOf(response, 'id', 'Id') || textOf(response, 'taskId', 'TaskId') || null;
  const taskNavigation = taskId
    ? accessModelChangeTaskNavigation(taskId)
    : null;

  const messages: Record<string, string> = {
    PendingApproval: `Solicitud creada para ${target}. Quedó pendiente de aprobación.`,
    WaitingManual: `Solicitud aprobada para ${target}. Espera envío manual al Worker.`,
    Queued: mode === 'AutomaticAfterApproval'
      ? `Solicitud creada para ${target}. Fue enviada automáticamente al Worker; el elemento sigue vigente hasta que la tarea se aplique.`
      : `Solicitud creada para ${target}. Fue enviada al Worker; el elemento sigue vigente hasta que la tarea se aplique.`,
    Blocked: `Solicitud aprobada para ${target}, pero el despacho automático quedó bloqueado${blockReason ? `: ${blockReason}` : '.'}`,
    DispatchFailed: `No se pudo despachar automáticamente la solicitud para ${target}${blockReason ? `: ${blockReason}` : '.'}`,
  };

  return {
    message: messages[status] ?? `Solicitud creada para ${target}. El estado real está disponible en Gobierno de cambios.`,
    taskId,
    taskNavigation,
  };
}
