import { NotificationState } from './NotificationState';
import type { NotificationEventState, NotificationSeverity, UserNotification } from './notificationTypes';

export function hasNotificationFollowUp(notice: UserNotification): boolean {
  return Boolean(notice.state && (notice.state.changedAt
    || notice.kind === 'ApprovalPending' && !['Pending', 'Unavailable'].includes(notice.state.code)
    || notice.kind === 'AccessReasonPending' && !['ReasonPending', 'Pending'].includes(notice.state.code)));
}

export function historicalNotificationState(notice: UserNotification): NotificationEventState {
  const severity: NotificationSeverity = ['Success', 'Error', 'Warning', 'Attention'].includes(notice.severity)
    ? notice.severity === 'Success' ? 'Success' : notice.severity === 'Error' ? 'Error'
      : notice.severity === 'Warning' ? 'Warning' : 'Attention' : 'Information';
  const isStart = notice.kind === 'ProcessStarted';
  const followUp = hasNotificationFollowUp(notice);
  const label = isStart ? 'Inicio registrado'
    : notice.kind === 'ApprovalPending' ? 'Aprobación solicitada'
    : notice.kind === 'AccessReasonPending' ? 'Motivo solicitado'
    : !followUp && notice.state ? notice.state.label
    : severity === 'Success' ? 'Finalizado correctamente' : severity === 'Error' ? 'Finalizado con errores'
    : severity === 'Warning' ? 'Finalizado con advertencias' : severity === 'Attention' ? 'Requiere atención' : 'Hecho registrado';
  return { code: isStart ? 'Started' : 'Historical', label, severity, description: '', decidedAt: null, decidedBy: null };
}

export function NotificationOutcomeState({ notice, showDates = false }: { notice: UserNotification; showDates?: boolean }) {
  return <div className="flex min-w-0 flex-col items-start gap-2" aria-label="Resultado y seguimiento">
    <div aria-label="Resultado de este intento"><NotificationState state={historicalNotificationState(notice)} showDate={false} /></div>
    {hasNotificationFollowUp(notice) && <div className="flex flex-col gap-1" aria-label="Seguimiento actual">
      <span className="text-xs text-secondary-color">Seguimiento actual</span>
      <NotificationState state={notice.state} showDate={showDates} />
    </div>}
  </div>;
}
