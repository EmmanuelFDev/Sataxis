import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';
import { OperationalDateCell } from '@/shared/ui/OperationalDateCell/OperationalDateCell';
import { NotificationOutcomeState } from './NotificationOutcomeState';
import type { NotificationDetail } from './notificationTypes';
import { NotificationProcessSummary } from './NotificationProcessSummary';
import { notificationResourceNavigation } from './notificationResourceNavigation';

export function NotificationResultSection({ detail, onNavigateResource }: {
  detail: NotificationDetail;
  onNavigateResource?: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
}) {
  const notice = detail.notification;
  const processTarget = notice.event?.primaryResource ? notificationResourceNavigation(notice.event.primaryResource) : null;
  const summary = notice.processSummary ?? (notice.state?.changedAt ? notice.summary : detail.context?.eventSummary ?? notice.summary);
  return <section className="flex min-w-0 flex-col gap-3 border-b border-soft pb-4" aria-label="Resultado del evento">
    <div className="flex min-w-0 flex-wrap items-start justify-between gap-3">
      <div><h3 className="m-0 text-sm font-medium text-secondary-color">
        {notice.kind.endsWith('Result') ? 'Resultado de la operación' : 'Hecho registrado'}</h3>
        <div className="mt-1 flex items-center gap-1 text-xs text-secondary-color">
          <span className='text-sm text-secondary-color'>{notice.eventDateLabel ?? 'Fecha del evento'}</span><OperationalDateCell value={notice.occurredAt} />
        </div>
      </div>
      <NotificationOutcomeState notice={notice} showDates />
    </div>
    {summary && (notice.processSummary
      ? <NotificationProcessSummary summary={notice.processSummary} resource={notice.event?.resource}
        resourceKind={notice.event?.primaryResource?.kind}
        target={processTarget} onNavigate={onNavigateResource} label="resultado de la operación" />
      : <ExpandableText text={summary} label="resultado de la operación" />)}
  </section>;
}
