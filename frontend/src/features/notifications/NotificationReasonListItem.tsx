import { NotificationActionDisclosure } from './NotificationActionDisclosure';
import { NotificationListItem, type NotificationListItemProps } from './NotificationListItem';
import { NotificationReasonForm } from './NotificationReasonForm';
import { notificationKindLabel } from './notificationPresentation';
import { useNotificationDetail } from './useNotifications';
import { notificationReasonVersion, type NotificationReasonDraft, type UserNotification } from './notificationTypes';

export function NotificationReasonListItem({ expanded, draft, onExpandedChange, onDraftChange, onRegister, ...item }:
  Omit<NotificationListItemProps, 'inlineAction'> & {
    expanded: boolean;
    draft: NotificationReasonDraft | null;
    onExpandedChange: (expanded: boolean) => void;
    onDraftChange: (draft: NotificationReasonDraft | null) => void;
    onRegister: (notice: UserNotification, draft: NotificationReasonDraft) => void;
  }) {
  const { notice, busy } = item;
  const query = useNotificationDetail(notice.id, expanded);
  const freshNotice = query.data?.notification ?? notice;
  const version = notificationReasonVersion(query.data);
  const initialLoading = query.isPending && !query.data;
  const unavailable = query.isError && !query.data;
  const available = Boolean(draft || (notice.requiresAction && freshNotice.requiresAction && !freshNotice.resourceDeleted));
  return <NotificationListItem {...item} inlineAction={<NotificationActionDisclosure
    label={notificationKindLabel(notice.kind)} message={notice.event ? undefined : 'Información del evento no disponible.'}
    expanded={expanded} available={available} busy={busy} onExpandedChange={onExpandedChange}>
    {initialLoading && <p role="status" className="m-0 text-sm text-secondary-color">Consultando las acciones disponibles…</p>}
    {query.isError && <p role="alert" className="m-0 text-sm text-secondary-color">No se pudieron actualizar las acciones. Vuelva a abrir el aviso para reintentar.</p>}
    <NotificationReasonForm draft={draft} version={version} busy={busy} blocked={unavailable}
      onDraftChange={onDraftChange} onRegister={value => onRegister(freshNotice, value)} />
  </NotificationActionDisclosure>} />;
}
