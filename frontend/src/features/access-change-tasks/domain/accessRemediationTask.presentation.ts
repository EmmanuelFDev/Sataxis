import type { StatusPresentation } from './accessChangeTask.presentation';
import type { AccessRemediationTask } from './accessRemediationTask.types';
import { translateStatus } from '@/features/worker-operations/domain/workerOperationPresentation';

/** El reintento de una ejecución fallida no es un primer envío ni un fallo de despacho. */
export function remediationQueuePresentation(task: Pick<AccessRemediationTask, 'status' | 'workerDispatch'>) {
  if (task.status === 'Failed') return {
    label: 'Reintentar', title: 'Reintentar operación', retry: true,
    description: 'La operación fallida volverá a enviarse al Worker.',
    pendingLabel: 'Reintentando…', successMessage: 'El reintento quedó enviado al Worker.',
  };
  if (task.workerDispatch?.canRetry) return {
    label: 'Reintentar despacho', title: 'Reintentar despacho al Worker', retry: true,
    description: 'Se reintentará el envío al Worker.',
    pendingLabel: 'Reintentando…', successMessage: 'Reintento de despacho enviado al Worker.',
  };
  return {
    label: 'Enviar al Worker', title: 'Enviar operación al Worker', retry: false,
    description: 'La operación se enviará al Worker para su ejecución.',
    pendingLabel: 'Enviando…', successMessage: 'Operación enviada al Worker.',
  };
}

export function resolveRemediationOperationalStatus(task: AccessRemediationTask): string {
  if (['Queued', 'Scheduled', 'Running', 'Retry', 'Paused'].includes(task.executionQueueStatus)) {
    return task.executionQueueStatus;
  }
  return task.status;
}

export function getRemediationStatusPresentation(status: string): StatusPresentation {
  const labels: Record<string, { label: string; baseLabel?: string; variant: StatusPresentation['variant'] }> = {
    Created: { label: 'Solicitada', variant: 'warning' },
    PendingApproval: { label: 'Pendiente de aprobación', variant: 'warning' },
    Approved: { label: 'Aprobada', variant: 'warning' },
    PendingExecution: { label: 'Pendiente de ejecución', variant: 'warning' },
    Queued: { label: 'En cola', variant: 'warning' },
    Scheduled: { label: 'Programada', variant: 'warning' },
    Paused: { label: 'En pausa', variant: 'warning' },
    Retry: { label: 'En reintento', variant: 'warning' },
    Completed: { label: 'Finalizada', variant: 'success' },
    Running: { label: 'En ejecución', variant: 'info' },
    Executed: { label: 'Ejecutada', variant: 'info' },
    VerificationPending: { label: 'Pendiente de verificación', variant: 'warning' },
    Verified: { label: 'Verificada', variant: 'success' },
    Closed: { label: 'Cerrada', variant: 'neutral' },
    Failed: { label: 'Fallida', variant: 'danger' },
    Cancelled: { label: 'Cancelada', variant: 'neutral' },
    Rejected: { label: 'Rechazada', variant: 'danger' },
  };

  const item = labels[status] ?? { label: translateStatus(status), variant: 'neutral' as const };
  return {
    ...item,
    baseLabel: item.baseLabel ?? item.label,
  };
}

export function getSeverityPresentation(severity?: string | null): StatusPresentation {
  const norm = (severity || '').toLowerCase();
  if (norm.includes('high') || norm.includes('alta') || norm.includes('crit')) {
    return { label: 'Alta', baseLabel: 'Alta', variant: 'danger' };
  }
  if (norm.includes('med') || norm.includes('media')) {
    return { label: 'Media', baseLabel: 'Media', variant: 'warning' };
  }
  if (norm.includes('low') || norm.includes('baja')) {
    return { label: 'Baja', baseLabel: 'Baja', variant: 'neutral' };
  }
  const label = severity || 'Normal';
  return { label, baseLabel: label, variant: 'neutral' };
}

export function workerDispatchModeLabel(mode: string): string {
  if (mode === 'AutomaticAfterApproval') return 'Automático después de aprobar';
  if (mode === 'Manual') return 'Manual';
  if (mode === 'Immediate') return 'Inmediato por política';
  return 'Sin definir';
}

export function workerDispatchStatusLabel(status: string): string {
  const labels: Record<string, string> = {
    PendingApproval: 'Pendiente de completar aprobaciones',
    WaitingManual: 'Espera despacho humano',
    Blocked: 'Despacho automático bloqueado',
    DispatchFailed: 'Falló el despacho automático',
    Queued: 'Enviada al Worker',
  };
  return labels[status] ?? status;
}

const REMEDIATION_LABELS: Record<string, string> = {
  GovernedPermissionGrant: 'Otorgamiento de Permiso Técnico',
  GovernedPermissionRevoke: 'Revocación de Permiso Técnico',
  GovernedRoleGrant: 'Otorgamiento de Rol Técnico',
  GovernedRoleRevoke: 'Revocación de Rol Técnico',
  GovernedAccountResolveOrLink: 'Resolución de Cuenta externa',
  GovernedAccountCreate: 'Creación de Cuenta',
  GovernedApplicationConnectorAccountRecipientSynchronization: 'Consultar y reconciliar acceso de la Aplicación',
  GovernedApplicationConnectorAccountRecipientClosureVerification: 'Verificar ausencia para retirar el vínculo',
  AutomaticPermissionGrant: 'Otorgamiento automático de Permiso',
  AutomaticPermissionRevoke: 'Revocación automática de Permiso',
  AutomaticRoleGrant: 'Otorgamiento automático de Rol',
  AutomaticRoleRevoke: 'Revocación automática de Rol',
  ExternalIdentityConflict: 'Conflicto de identidad externa',
  ManualGrant: 'Otorgamiento manual',
  ManualRevoke: 'Revocación manual',
  ManualReview: 'Revisión manual',
  RevokeDirectPermission: 'Revocar permiso técnico directo',
  RevokeDirectRole: 'Revocar Rol Técnico directo',
  RemoveDirectAccount: 'Eliminar cuenta técnica directa',
  ReconcileObservedAccess: 'Reconciliar acceso observado',
};

export function remediationOperationLabel(type: string): string {
  const normalized = (type || '').toLowerCase();
  if (normalized === 'grant') return 'Otorgar acceso';
  if (normalized === 'revoke') return 'Revocar acceso';
  if (REMEDIATION_LABELS[type]) return REMEDIATION_LABELS[type];

  if (normalized.includes('resolveorlink')) return 'Resolver identidad externa';
  if (normalized.includes('revoke')) return 'Revocar acceso técnico';
  if (normalized.includes('grant')) return 'Otorgar acceso técnico';
  if (normalized.includes('create')) return 'Crear acceso técnico';
  if (normalized.includes('disable')) return 'Desactivar acceso técnico';
  return type || 'Operación gobernada';
}

export function remediationStatusLabel(status: string): string {
  return getRemediationStatusPresentation(status).label;
}

export interface ParsedConnectorOperation {
  connectorCode?: string;
  status?: string;
  message?: string;
  executed?: boolean;
  verified?: boolean;
  failureCode?: string;
}

export interface ParsedRemediationResultSummary {
  isJson: boolean;
  rawJson?: string;
  plainText?: string;
  operation?: string;
  externalMutationStarted?: boolean;
  operations?: ParsedConnectorOperation[];
  singleMessage?: string;
  failureCode?: string;
}

export function parseRemediationResultSummary(summary: string | null | undefined): ParsedRemediationResultSummary {
  if (!summary || !summary.trim()) {
    return { isJson: false };
  }
  const trimmed = summary.trim();
  if (!trimmed.startsWith('{') && !trimmed.startsWith('[')) {
    return { isJson: false, plainText: trimmed };
  }
  try {
    const parsed = JSON.parse(trimmed);
    if (parsed && typeof parsed === 'object') {
      const ops: ParsedConnectorOperation[] = [];
      if (Array.isArray(parsed.operations)) {
        for (const op of parsed.operations) {
          if (op && typeof op === 'object') {
            ops.push({
              connectorCode: op.ConnectorCode || op.connectorCode || '',
              status: op.Status || op.status || '',
              message: op.Message || op.message || '',
              executed: Boolean(op.Executed ?? op.executed),
              verified: Boolean(op.Verified ?? op.verified),
              failureCode: op.FailureCode || op.failureCode || '',
            });
          }
        }
      }
      return {
        isJson: true,
        rawJson: JSON.stringify(parsed, null, 2),
        operation: parsed.operation || '',
        externalMutationStarted: Boolean(parsed.externalMutationStarted),
        operations: ops.length > 0 ? ops : undefined,
        singleMessage: parsed.message || parsed.Message || '',
        failureCode: parsed.failureCode || parsed.FailureCode || '',
      };
    }
    return { isJson: false, plainText: trimmed };
  } catch {
    return { isJson: false, plainText: trimmed };
  }
}

export function getRemediationResultLines(task: AccessRemediationTask): string[] {
  const lines: string[] = [];

  if (task.errorMessage) {
    lines.push(`Error: ${task.errorMessage}`);
  }

  if (task.executionErrorMessage && task.executionErrorMessage !== task.errorMessage) {
    lines.push(`Error de cola: ${task.executionErrorMessage}`);
  }

  if (task.retryBlockReason) {
    lines.push(`Bloqueo de reintento: ${task.retryBlockReason}`);
  }

  if (task.resultSummary) {
    const parsed = parseRemediationResultSummary(task.resultSummary);
    if (parsed.isJson) {
      if (parsed.operations && parsed.operations.length > 0) {
        for (const op of parsed.operations) {
          const prefix = op.connectorCode ? `[${op.connectorCode}] ` : '';
          const msg = op.message || (op.status ? `Estado: ${getRemediationStatusPresentation(op.status).label}` : 'Operación de conector');
          const code = op.failureCode ? ` (${op.failureCode})` : '';
          lines.push(`${prefix}${msg}${code}`);
        }
      } else if (parsed.singleMessage) {
        const code = parsed.failureCode ? ` (${parsed.failureCode})` : '';
        lines.push(`${parsed.singleMessage}${code}`);
      } else {
        lines.push(task.resultSummary);
      }
    } else if (parsed.plainText) {
      lines.push(parsed.plainText);
    }
  }

  if (task.executionProgressMessage) {
    lines.push(task.executionProgressMessage);
  }

  if (task.observation) {
    lines.push(`Consulta posterior: ${getRemediationStatusPresentation(task.observation.status).label}`);
  }

  return lines;
}
