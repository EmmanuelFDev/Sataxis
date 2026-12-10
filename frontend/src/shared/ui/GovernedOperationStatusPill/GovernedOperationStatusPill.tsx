import { Ban, CheckCircle2, ChevronDown, CircleAlert, Clock3, Loader2, LoaderCircle, RefreshCw, type LucideIcon } from 'lucide-react';
import { Link, useNavigate } from 'react-router-dom';
import type { GovernedOperationApprovalSummary, GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import { operationTaskNavigation } from '@/shared/governed-operations/operationTaskNavigation';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { translateGovernedOperationWaitingReason } from '@/shared/governed-operations/governedOperationWaitingReasonPresentation';
import { hasVisibleGovernedOperation } from '@/shared/governed-operations/governedOperationSchema';

export interface GovernedOperationStatusPillProps {
  purpose?: 'pending' | 'history';
  operation: GovernedOperationSummary;
  className?: string;
  beforeNavigate?: () => boolean | Promise<boolean>;
  onOpenContext?: () => void;
}

function systemSecurityActionLabel(operationType: string): string | undefined {
  return {
    UpdateSystemRoles: 'Roles',
    UpdateSystemGroups: 'Grupos',
    UpdateSystemAssignments: 'Membresías',
    UpdateSystemPermissions: 'Permisos',
  }[operationType];
}

function actionLabel(operation: GovernedOperationSummary): string {
  if (operation.actionLabel) return operation.actionLabel;
  const securityAction = systemSecurityActionLabel(operation.operationType);
  if (securityAction) return securityAction;
  return {
    Create: 'Creación',
    UpdateAttributes: 'Edición',
    UpdateConnectors: 'Conectores',
    UpdateExternalIdentifier: 'Identificador externo',
    UpdateMainAccount: 'Cuenta principal',
    UpdateOwnership: 'Titularidad',
    UpdatePrimaryOrganizationalPosition: 'Posición principal',
    RotateCredentials: 'Cambio de credenciales',
    Activate: 'Activación',
    Deactivate: 'Desactivación',
    Delete: 'Eliminación',
    ChangeTechnicalComposition: 'Composición',
    AssignRelation: 'Asignación',
    RemoveRelation: 'Retiro',
    Expire: 'Expiración',
    Grant: 'Concesión',
    Revoke: 'Revocación',
    ExtendValidity: 'Prórroga',
    Reconcile: 'Reconciliación',
    Move: 'Traslado',
    MoveOrganizationalPosition: 'Traslado',
    RunManually: 'Ejecución',
  }[operation.operationType] ?? operation.operationLabel ?? 'Cambio';
}

interface GovernedOperationPresentation {
  label: string;
  compactLabel?: string;
  heading?: string;
  statusLabel?: string;
  variant: PillVariant;
  Icon: LucideIcon;
}

function personOrganizationalHeading(
  operation: GovernedOperationSummary,
  action: string,
): string | undefined {
  if (operation.entityType !== 'PersonOrganizationalAssignment') return undefined;
  const position = operation.compactElementLabel?.trim();
  const transition = operation.transitionLabel?.trim();
  const withPosition = (label: string) => position ? `${label}: ${position}` : label;
  const withTransition = (label: string) => transition
    ? `${label}: ${transition}`
    : withPosition(label);
  return ({
    'Asignación principal': withTransition('Cambio de posición'),
    'Posición principal': withTransition('Cambio de posición'),
    'Edición': withPosition('Modificación de posición'),
    'Traslado y edición': withTransition('Traslado de posición'),
    'Asignación': withPosition('Asignación de posición'),
    'Retiro': withPosition('Finalización de posición'),
    'Vencimiento': withPosition('Vencimiento de posición'),
    'Traslado': withTransition('Traslado de posición'),
    'Vuelta': withTransition('Vuelta de posición'),
    'Cancelación': withPosition('Cancelación del cambio de posición'),
    'Cancelación del traslado': withPosition('Cancelación del traslado'),
    'Cancelación de la vuelta': withPosition('Cancelación de la vuelta'),
    'Cancelación del retiro': withPosition('Cancelación de la finalización'),
    'Cancelación de la asignación': withPosition('Cancelación de la asignación'),
  } as Record<string, string | undefined>)[action];
}

function positionRelationshipHeading(
  operation: GovernedOperationSummary,
  action: string,
): string | undefined {
  const elementType = operation.elementTypeLabel?.trim();
  if (elementType !== 'Posición' && elementType !== 'Posición principal'
    && elementType !== 'Posición secundaria' && elementType !== 'Posición en Unidad') return undefined;
  const positionKind = elementType.toLocaleLowerCase('es');
  return ({
    'Creación': `Asignación de ${positionKind}`,
    'Asignación': `Asignación de ${positionKind}`,
    'Retiro': `Finalización de ${positionKind}`,
    'Eliminación': `Finalización de ${positionKind}`,
    'Vencimiento': `Vencimiento de ${positionKind}`,
    'Expiración': `Vencimiento de ${positionKind}`,
    'Edición': `Cambio de ${positionKind}`,
    'Asignación principal': `Cambio de ${positionKind}`,
    'Posición principal': `Cambio de ${positionKind}`,
    'Traslado': `Traslado de ${positionKind}`,
    'Traslado y edición': `Traslado de ${positionKind}`,
    'Vuelta': `Vuelta de ${positionKind}`,
    'Cancelación': `Cancelación del cambio de ${positionKind}`,
    'Cancelación del traslado': `Cancelación del traslado de ${positionKind}`,
    'Cancelación de la vuelta': `Cancelación de la vuelta de ${positionKind}`,
    'Cancelación del retiro': `Cancelación de la finalización de ${positionKind}`,
    'Cancelación de la asignación': `Cancelación de la asignación de ${positionKind}`,
  } as Record<string, string | undefined>)[action];
}

function presentationState(operation: GovernedOperationSummary, includeAction = true): GovernedOperationPresentation {
  if (operation.operationalRecovery) {
    const name = includeAction ? operation.operationLabel?.trim() || actionLabel(operation) : '';
    const label = (status: string) => name ? `${name} · ${status}` : status;
    if (operation.presentationState === 'DerivedWorkRunning') return {
      label: label('Trabajos derivados en curso'), compactLabel: label('Reintento en curso'),
      variant: 'blue' as PillVariant, Icon: LoaderCircle,
    };
    if (operation.presentationState === 'PendingVerification') return {
      label: label('Verificación pendiente'), compactLabel: label('Verificación pendiente'),
      variant: 'amber' as PillVariant, Icon: Clock3,
    };
    return {
      label: label(operation.presentationState === 'RequiresAttention' ? 'Fallos pendientes' : 'Operabilidad recuperada'),
      compactLabel: label(operation.presentationState === 'RequiresAttention' ? 'Fallos pendientes' : 'Operabilidad recuperada'),
      variant: 'amber' as PillVariant, Icon: CircleAlert,
    };
  }
  const action = includeAction ? actionLabel(operation) : '';
  const compactAction = includeAction ? {
    Create: 'Creación',
    UpdateAttributes: 'Edición',
    RotateCredentials: 'Rotación',
    Activate: 'Activar',
    Deactivate: 'Desactivar',
    Delete: 'Eliminación',
    ChangeTechnicalComposition: 'Composición',
    AssignRelation: 'Asignación',
    RemoveRelation: 'Retiro',
    Expire: 'Expiración',
    Grant: 'Concesión',
    Revoke: 'Revocación',
    ExtendValidity: 'Prórroga',
    Reconcile: 'Reconciliar',
    Move: 'Traslado',
    MoveOrganizationalPosition: 'Traslado',
    RunManually: 'Ejecución',
  }[operation.operationType] ?? systemSecurityActionLabel(operation.operationType) ?? 'Cambio' : '';

  switch (operation.presentationState) {
    case 'DerivedWorkRunning':
      return { label: 'Trabajos derivados en curso', variant: 'blue' as PillVariant, Icon: LoaderCircle };
    case 'OrganizationalAccessScheduled':
      return { label: 'Aplicación de accesos en espera', variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'OrganizationalAccessRunning':
      return { label: 'Aplicando accesos', variant: 'blue' as PillVariant, Icon: LoaderCircle };
    case 'OrganizationalAccessRetry':
      return { label: 'Reintentando aplicación de accesos', variant: 'blue' as PillVariant, Icon: RefreshCw };
    case 'OrganizationalAccessPending':
      return { label: 'Aplicación de accesos pendiente', variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'OrganizationalAccessFailed':
    case 'OrganizationalAccessFailedRunning':
      return { label: 'Error al aplicar accesos', variant: 'rose' as PillVariant, Icon: CircleAlert };
    case 'OrganizationalAccessRejected':
    case 'OrganizationalAccessRejectedRunning':
      return { label: 'Aplicación de accesos rechazada', variant: 'slate' as PillVariant, Icon: Ban };
    case 'PendingApproval':
      return { label: `${action} pendiente de aprobación`, compactLabel: `${compactAction} por aprobar`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'WaitingManual':
      return { label: `${action} espera envío`, compactLabel: `${compactAction} sin enviar`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'PendingExecution':
      return { label: `${action} pendiente de ejecución`, variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'AccessRequested':
      return { label: `${action} solicitada`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'ApprovedPendingExecution':
      return { label: `${action} aprobada · ejecución pendiente`, variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'Scheduled':
      return { label: `${action} programada`, compactLabel: `${compactAction} programada`, variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'WaitingPredecessor':
      return { label: `${action} espera tarea anterior`, compactLabel: `${compactAction} en espera`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'WaitingResource':
      return { label: `${action} bloqueada`, compactLabel: `${compactAction} bloqueada`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'Queued':
      return { label: `${action} en cola`, compactLabel: `${compactAction} en cola`, variant: 'blue' as PillVariant, Icon: Clock3 };
    case 'Running':
      return {
        label: action ? `${action} en curso` : 'En ejecución',
        compactLabel: compactAction ? `${compactAction} en curso` : 'En ejecución',
        variant: 'blue' as PillVariant,
        Icon: LoaderCircle,
      };
    case 'Paused':
      return { label: `${action} en pausa`, compactLabel: `${compactAction} en pausa`, variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'Retry':
      return { label: `${action} en reintento`, compactLabel: `Reintento · ${compactAction.toLocaleLowerCase()}`, variant: 'blue' as PillVariant, Icon: RefreshCw };
    case 'Failed':
      return { label: `${action} fallida`, compactLabel: `${compactAction} fallida`, variant: 'rose' as PillVariant, Icon: CircleAlert };
    case 'Applied':
      return { label: 'Aplicado', variant: 'emerald' as PillVariant, Icon: CheckCircle2 };
    case 'RequiresAttention':
      if (operation.childSummary.active > 0) return {
        label: 'Reintentando trabajos derivados', compactLabel: 'Reintento en curso',
        variant: 'blue' as PillVariant, Icon: RefreshCw,
      };
      return operation.applied
        ? { label: 'Aplicado con errores derivados', compactLabel: 'Aplicado con errores', variant: 'rose' as PillVariant, Icon: CircleAlert }
        : { label: 'Error pendiente de resolución', compactLabel: 'Error por resolver', variant: 'rose' as PillVariant, Icon: CircleAlert };
    case 'PendingVerification':
      return { label: 'Verificación de accesos pendiente', compactLabel: 'Verificación pendiente', variant: 'amber' as PillVariant, Icon: Clock3 };
    case 'DispatchFailed':
      return { label: `${action} sin enviar`, compactLabel: `${compactAction} sin enviar`, variant: 'rose' as PillVariant, Icon: CircleAlert };
    case 'Cancelled':
      return { label: `${action} cancelada`, compactLabel: `${compactAction} cancelada`, variant: 'slate' as PillVariant, Icon: Ban };
    case 'Rejected':
      return { label: `${action} rechazada`, compactLabel: `${compactAction} rechazada`, variant: 'slate' as PillVariant, Icon: Ban };
    case 'AppliedWithChildren':
      return operation.childSummary.failed > 0
        ? { label: 'Aplicado con errores derivados', compactLabel: 'Aplicado con errores', variant: 'rose' as PillVariant, Icon: CircleAlert }
        : operation.childSummary.rejected > 0
          ? { label: 'Aplicado con trabajos rechazados', compactLabel: 'Aplicado con rechazos', variant: 'slate' as PillVariant, Icon: Ban }
          : operation.childSummary.cancelled > 0
            ? { label: 'Aplicado con trabajos cancelados', compactLabel: 'Aplicado · cancelaciones', variant: 'amber' as PillVariant, Icon: Ban }
            : operation.entityType === 'ScheduledJob' && operation.operationType === 'RunManually'
              ? { label: `${action} pendiente de finalizar`, compactLabel: `${compactAction} pendiente`, variant: 'blue' as PillVariant, Icon: Clock3 }
              : { label: 'Reconciliación pendiente', compactLabel: 'Pendiente de conciliar', variant: 'blue' as PillVariant, Icon: RefreshCw };
    default:
      return { label: `${action} pendiente`, compactLabel: `${compactAction} pendiente`, variant: 'amber' as PillVariant, Icon: Clock3 };
  }
}

function presentation(operation: GovernedOperationSummary): GovernedOperationPresentation {
  const action = actionLabel(operation);
  const accessTaskHeading = operation.taskKind === 'AccessRemediationTask'
    ? operation.operationLabel?.trim()
    : undefined;
  const organizationalTransition = personOrganizationalHeading(operation, action);
  const positionRelationship = positionRelationshipHeading(operation, action);
  const organizationalAssignmentAction = operation.entityType === 'PersonOrganizationalAssignment'
    && operation.actionLabel?.trim()
    ? `${operation.elementTypeLabel?.trim() || 'Posición'} · ${operation.actionLabel.trim()}`
    : undefined;
  const prefix = accessTaskHeading || organizationalTransition || positionRelationship || organizationalAssignmentAction || (operation.elementTypeLabel
    ? operation.elementTypeLabel === action ? action : `${operation.elementTypeLabel} - ${action}`
    : operation.actionLabel);
  const state = presentationState(operation, !prefix);
  const status = state.label.trim();
  const compactStatus = accessTaskHeading && operation.presentationState === 'RequiresAttention'
    ? 'Ejecución fallida'
    : (state.compactLabel ?? state.label).trim();
  const capitalizedStatus = status.charAt(0).toLocaleUpperCase('es') + status.slice(1);
  const capitalizedCompactStatus = compactStatus.charAt(0).toLocaleUpperCase('es') + compactStatus.slice(1);
  return prefix
    ? {
      ...state, label: `${prefix} - ${capitalizedStatus}`,
      compactLabel: `${prefix} - ${capitalizedCompactStatus}`,
      heading: prefix,
      statusLabel: capitalizedCompactStatus
    }
    : state;
}

export function governedOperationStatusLabel(operation: GovernedOperationSummary): string {
  return presentation(operation).label;
}

function approvalTooltipLabel(approval: GovernedOperationApprovalSummary): string {
  const progress = ` (${approval.approvalCount}/${approval.requiredApprovalCount})`;
  const status = approval.status === 'NotRequired' ? 'sin aprobación requerida'
    : approval.status === 'Pending' ? `aprobación pendiente${progress}`
      : approval.status === 'Approved' ? 'aprobación obtenida'
        : approval.status === 'Rejected' ? 'aprobación rechazada'
          : approval.status === 'Cancelled' ? 'aprobación cancelada'
            : approval.status === 'Superseded' ? 'versión anterior'
              : 'flujo no disponible';
  return `${systemSecurityActionLabel(approval.operationType) ?? approval.operationLabel}: ${status}`;
}

function jointTooltipStatus(operation: GovernedOperationSummary, state: string): string {
  if (operation.presentationState === 'Rejected') return 'Propuesta rechazada; ningún cambio aplicado';
  if (operation.presentationState === 'PendingApproval') return 'Aplicación conjunta';
  if (operation.presentationState === 'WaitingManual' && operation.workerDispatch?.mode === 'Manual')
    return 'Aplicación conjunta; envío manual pendiente';
  const globalState = operation.presentationState === 'Queued' ? 'En cola'
    : state.charAt(0).toLocaleUpperCase('es') + state.slice(1);
  return `Aplicación conjunta · ${globalState}`;
}

export function governedOperationCompactStatusLabel(operation: GovernedOperationSummary): string {
  const { label, compactLabel = label } = presentation(operation);
  return compactLabel;
}

function derivedFailureCountLabel(failed: number): string {
  return failed === 1
    ? '1 trabajo derivado con error'
    : `${failed} trabajos derivados con error`;
}

function governedOperationVisiblePillLabel(
  operation: GovernedOperationSummary,
  heading?: string,
): string {
  if (operation.operationalRecovery) {
    if (operation.presentationState === 'DerivedWorkRunning') {
      const active = operation.childSummary.active;
      return active === 1 ? 'Reintentando 1 trabajo derivado' : `Reintentando ${active} trabajos derivados`;
    }
    if (operation.presentationState === 'PendingVerification') return 'Verificando accesos derivados';
    if (operation.presentationState === 'RequiresAttention') {
      const failed = operation.childSummary.failed + operation.childSummary.rejected;
      if (failed > 0) return derivedFailureCountLabel(failed);
    }
  }
  const task = heading ?? actionLabel(operation);
  if (operation.presentationState === 'RequiresAttention' && operation.childSummary.active > 0) {
    const active = operation.childSummary.active;
    return active === 1 ? 'Reintentando 1 trabajo derivado' : `Reintentando ${active} trabajos derivados`;
  }
  if (operation.operationalRecovery?.incidentsRemainOpen
    && operation.presentationState !== 'DerivedWorkRunning'
    && operation.presentationState !== 'PendingVerification') return `${task} · Fallos abiertos`;

  const isGenericExecution = operation.operationType === 'RunManually' || task === 'Ejecución';
  if (isGenericExecution) {
    switch (operation.presentationState) {
      case 'Queued':
      case 'Scheduled':
        return 'En cola';
      case 'Running':
      case 'DerivedWorkRunning':
        return 'En ejecución';
      case 'PendingExecution':
      case 'ApprovedPendingExecution':
        return 'Pendiente de ejecución';
      case 'Paused':
        return 'Ejecución en pausa';
    }
  }

  switch (operation.presentationState) {
    case 'PendingApproval':
      return `${task} por aprobar`;
    case 'Queued':
    case 'Scheduled':
      return `${task} en cola`;
    case 'Running':
    case 'DerivedWorkRunning':
      return `${task} en curso`;
    case 'OrganizationalAccessScheduled':
    case 'OrganizationalAccessPending':
    case 'OrganizationalAccessRunning':
      return `${task} en curso`;
    case 'OrganizationalAccessRetry':
    case 'Retry':
      return `${task} en reintento`;
    case 'OrganizationalAccessFailed':
    case 'OrganizationalAccessFailedRunning':
    case 'Failed':
    case 'RequiresAttention':
    case 'DispatchFailed':
      if (operation.childSummary.failed > 0) {
        return `${task} · ${derivedFailureCountLabel(operation.childSummary.failed)}`;
      }
      return `${task} · Error`;
    case 'WaitingResource':
      return `${task} · Bloqueada`;
    case 'OrganizationalAccessRejected':
    case 'OrganizationalAccessRejectedRunning':
    case 'Rejected':
      return `${task} · Rechazada`;
    case 'Cancelled':
      return `${task} · Cancelada`;
    case 'AppliedWithChildren':
      if (operation.childSummary.failed > 0) {
        return `${task} · ${derivedFailureCountLabel(operation.childSummary.failed)}`;
      }
      if (operation.childSummary.rejected > 0) return `${task} · Con rechazos`;
      if (operation.childSummary.cancelled > 0) return `${task} · Con cancelaciones`;
      if (operation.childSummary.active > 0) return `${task} en curso`;
      return `${task} pendiente de finalizar`;
    default:
      return task;
  }
}

export function governedOperationAlertPresentation(operation: GovernedOperationSummary): {
  actionName: string;
  pillLabel: string;
  variant: PillVariant;
  statusLabel: string;
  isRunning: boolean;
} {
  const pres = presentation(operation);
  const pillLabel = governedOperationVisiblePillLabel(operation, pres.heading);
  return {
    actionName: pres.heading ?? actionLabel(operation),
    pillLabel,
    variant: pres.variant,
    statusLabel: pres.statusLabel ?? pres.label,
    isRunning: showsOperationalActivity(operation),
  };
}

function showsOperationalActivity(operation: GovernedOperationSummary): boolean {
  if (operation.presentationState === 'AppliedWithChildren' || operation.presentationState === 'RequiresAttention') {
    return operation.childSummary.active > 0;
  }
  return [
    'Queued',
    'Running',
    'DerivedWorkRunning',
    'OrganizationalAccessScheduled',
    'OrganizationalAccessPending',
    'OrganizationalAccessRunning',
    'OrganizationalAccessRetry',
    'Retry',
  ].includes(operation.presentationState);
}

export type GovernedOperationTableStatus = 'pending' | 'running' | 'failed';

export const GOVERNED_OPERATION_TABLE_STATUS_PRESENTATION: Record<GovernedOperationTableStatus, {
  label: string;
  variant: PillVariant;
}> = {
  pending: { label: 'Pendiente', variant: 'amber' },
  running: { label: 'En curso', variant: 'blue' },
  failed: { label: 'Ejecución fallida', variant: 'rose' },
};

function governedOperationTableStatus(operation: GovernedOperationSummary): GovernedOperationTableStatus {
  if ([
    'OrganizationalAccessFailed',
    'OrganizationalAccessFailedRunning',
    'Failed',
    'RequiresAttention',
    'DispatchFailed',
  ].includes(operation.presentationState)) return 'failed';
  if ([
    'DerivedWorkRunning',
    'OrganizationalAccessRunning',
    'OrganizationalAccessRetry',
    'Queued',
    'Running',
    'Retry',
  ].includes(operation.presentationState)) return 'running';
  return 'pending';
}

export function governedOperationTablePresentation(operation: GovernedOperationSummary): {
  taskLabel: string;
  taskSubtitle: string;
  statusCategory: GovernedOperationTableStatus;
  statusLabel: string;
  statusVariant: PillVariant;
} {
  const taskLabel = operation.operationLabel?.trim() || operation.actionLabel?.trim() || actionLabel(operation);
  const statusCategory = governedOperationTableStatus(operation);
  const status = GOVERNED_OPERATION_TABLE_STATUS_PRESENTATION[statusCategory];
  return {
    taskLabel,
    taskSubtitle: operation.elementLabel?.trim() || operation.summary.trim(),
    statusCategory,
    statusLabel: status.label,
    statusVariant: status.variant,
  };
}

export function governedOperationStatusTooltip(operation: GovernedOperationSummary): string {
  const state = presentationState(operation, false).label.trim();
  const dispatch = operation.workerDispatch;
  const dispatchIssue = dispatch?.status === 'Blocked' || dispatch?.status === 'DispatchFailed'
    ? dispatch.blockReason : null;
  const rawIssue = operation.errorMessage.trim() || dispatchIssue?.trim()
    || (operation.operationalRecovery ? operation.waitingReason?.trim() : undefined);
  const issue = rawIssue ? translateGovernedOperationWaitingReason(rawIssue) : undefined;
  const recoveryStatus = operation.operationalRecovery
    ? operation.presentationState === 'DerivedWorkRunning'
      ? `Reintentando ${operation.childSummary.active} ${operation.childSummary.active === 1 ? 'trabajo derivado' : 'trabajos derivados'}`
      : operation.presentationState === 'RequiresAttention'
        && operation.childSummary.failed + operation.childSummary.rejected > 0
        ? `${operation.childSummary.failed + operation.childSummary.rejected} trabajos derivados terminaron con error`
        : null
    : null;
  const derivedFailureStatus = !operation.operationalRecovery
    && ['RequiresAttention', 'AppliedWithChildren'].includes(operation.presentationState)
    && operation.childSummary.failed + operation.childSummary.rejected > 0
    ? derivedFailureCountLabel(operation.childSummary.failed + operation.childSummary.rejected)
    : null;
  const approvals = operation.operationApprovals ?? [];
  if (!operation.elementLabel && !operation.actionLabel && approvals.length <= 1
    && operation.presentationState === 'PendingApproval' && dispatch) {
    const missing = Math.max(dispatch.requiredApprovalCount - dispatch.approvalCount, 0);
    const progress = missing === 1 ? 'Falta 1 aprobación' : missing > 1
      ? `Faltan ${missing} aprobaciones` : 'Aprobación pendiente de aplicación';
    return `${[operation.operationLabel ?? actionLabel(operation), progress, issue]
      .filter(Boolean).join('. ')}.`;
  }
  const description = approvals.length > 1 ? [
    operation.elementLabel,
    ...approvals.map(approvalTooltipLabel),
    jointTooltipStatus(operation, state),
  ] : [
    operation.elementLabel ?? systemSecurityActionLabel(operation.operationType) ?? operation.operationLabel ?? actionLabel(operation),
    operation.elementLabel ? actionLabel(operation) : null,
    state.charAt(0).toLocaleUpperCase('es') + state.slice(1),
  ];
  const parts = [
    ...description,
    recoveryStatus,
    derivedFailureStatus,
    issue ? issue.length > 160 ? `${issue.slice(0, 157)}…` : issue : null,
  ].filter((part): part is string => Boolean(part));
  return [...new Set(parts)].join(' · ');
}

export function GovernedOperationStatusPill({
  operation,
  purpose = 'pending',
  className,
  beforeNavigate,
  onOpenContext,
}: GovernedOperationStatusPillProps) {
  const navigate = useNavigate();
  const context = useEntityOperationContext();
  const { label, heading, variant } = presentation(operation);
  const requestingRetry = context?.pendingTaskIds?.has(operation.taskId) === true;
  const visibleLabel = requestingRetry
    ? 'Solicitando reintento…'
    : governedOperationVisiblePillLabel(operation, heading);
  const navigation = operationTaskNavigation(operation);
  if (purpose === 'pending' && !hasVisibleGovernedOperation(operation)) return null;
  // Consultar la tarea sigue disponible cuando la fila no permite edición.
  return (
    <Link
      className="governedTaskPillTrigger inline-flex min-w-0 max-w-full overflow-hidden rounded-md no-underline outline-none hover:no-underline"
      data-operation-trigger={operation.taskId}
      aria-disabled={false}
      aria-haspopup={context ? 'menu' : undefined}
      aria-expanded={context ? context.menuTaskId === operation.taskId : undefined}
      to={navigation.to}
      state={navigation.state}
      replace={navigation.replace}
      onPointerDown={event => event.stopPropagation()}
      onDoubleClick={event => event.stopPropagation()}
      onClick={async event => {
        event.stopPropagation();
        if (context && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && event.button === 0) {
          event.preventDefault();
          onOpenContext?.();
          context.open({ operation, beforeNavigate, anchor: event.currentTarget });
          return;
        }
        if (!beforeNavigate || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button !== 0) return;
        event.preventDefault();
        if (await beforeNavigate()) navigate(navigation.to, { state: navigation.state });
      }}
      aria-label={`${requestingRetry ? 'Solicitando reintento' : label}. ${context ? operation.canManageFromContext === false ? 'Ver estado' : 'Ver acciones' : 'Ir a tarea gobernada'}`}
    >
      <Pill
        size="sm"
        variant="slate" glowColor={requestingRetry ? 'blue' : variant} showIcon={!requestingRetry}
        className={`governedTaskPill flex max-w-full items-center gap-2 ${className ?? ''}`.trim()}
        title={governedOperationStatusTooltip(operation)}
        tooltipTriggerClassName="inline-flex min-w-0 max-w-full"
      >
        <span className="governedTaskPillLabel governedTaskPillLine font-medium">
          {visibleLabel}
        </span>
        {requestingRetry && <Loader2
          className="size-3 shrink-0 animate-spin text-info"
          aria-hidden="true"
        />}
        {context && <>
          {showsOperationalActivity(operation) && <Loader2
            className="size-3 shrink-0 animate-spin text-info"
            aria-hidden="true"
          />}
          <ChevronDown className="size-3 shrink-0 text-secondary-color" aria-hidden="true" />
        </>}
      </Pill>
    </Link>
  );
}
