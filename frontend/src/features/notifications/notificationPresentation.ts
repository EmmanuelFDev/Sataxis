import type { NotificationKind, UserNotification } from './notificationTypes';

const NOTIFICATION_KIND_LABELS: Record<NotificationKind, string> = {
  ApprovalPending: 'Solicitud de aprobación',
  ApprovalResolved: 'Aprobación resuelta',
  ProcessResult: 'Resultado de proceso',
  ProcessStarted: 'Inicio de proceso',
  ProcessControl: 'Control de proceso',
  ProcessAttention: 'Requiere atención',
  ConnectorFailure: 'Fallo de conector',
  ConnectorRecovery: 'Recuperación de conector',
  AccessExecutionResult: 'Ejecución de acceso',
  AccessVerificationResult: 'Verificación de acceso',
  AccessReasonPending: 'Ingreso de motivo',
  OrganizationalEvent: 'Evento organizativo',
};

export function notificationKindLabel(kind: string): string {
  return NOTIFICATION_KIND_LABELS[kind as NotificationKind] ?? kind;
}

export function notificationDisplayTitle(notice: UserNotification): string {
  if (notice.kind === 'AccessReasonPending') return notificationKindLabel(notice.kind);
  return notice.title.trim();
}

export function showsNotificationOperation(kind: string): boolean {
  return kind === 'ApprovalPending' || kind === 'ApprovalResolved' || kind === 'AccessReasonPending';
}
