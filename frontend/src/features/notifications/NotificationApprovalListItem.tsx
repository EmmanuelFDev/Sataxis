import type { notificationResourceNavigation } from './notificationResourceNavigation';
import type { UserNotification } from './notificationTypes';
import { useNotificationDetail } from './useNotifications';
import { NotificationApprovalPanel } from './NotificationApprovalPanel';
import { NotificationListItem } from './NotificationListItem';
import type { ApprovalDecisionTarget } from '@/shared/governed-operations/approvalFlow';

export function NotificationApprovalListItem({
  notice,
  expanded,
  comment,
  obligationId,
  busy,
  onExpandedChange,
  onCommentChange,
  onObligationChange,
  onDecide,
  onOpen,
  onRead,
  onArchive,
  onNavigateResource,
}: {
  notice: UserNotification;
  expanded: boolean;
  comment: string;
  obligationId?: string;
  busy: boolean;
  onExpandedChange: (expanded: boolean) => void;
  onCommentChange: (comment: string) => void;
  onObligationChange?: (id: string) => void;
  onDecide: (notice: UserNotification, approve: boolean, target?: ApprovalDecisionTarget) => void;
  onOpen: () => void;
  onRead: () => void;
  onArchive: () => void;
  onNavigateResource?: (target: NonNullable<ReturnType<typeof notificationResourceNavigation>>) => void;
}) {
  const query = useNotificationDetail(notice.id, expanded);
  const freshNotice = query.data?.notification ?? notice;
  const approvalFlow = query.data?.approvalFlow;
  // Un refetch en segundo plano no invalida la última respuesta autoritativa.
  // Mantenerla visible evita que textarea y botones desaparezcan al recuperar
  // el foco de la pestaña; el backend vuelve a validar la decisión al enviarla.
  const ready = Boolean(query.data);

  return <NotificationListItem
    notice={notice}
    busy={busy}
    inlineAction={<NotificationApprovalPanel
      notice={freshNotice}
      approvalFlow={approvalFlow}
      ready={ready}
      loading={query.isPending && !query.data}
      error={query.isError}
      expanded={expanded}
      comment={comment}
      obligationId={obligationId}
      busy={busy}
      onExpandedChange={onExpandedChange}
      onCommentChange={onCommentChange}
      onObligationChange={onObligationChange}
      onDecide={onDecide}
    />}
    onOpen={onOpen}
    onRead={onRead}
    onArchive={onArchive}
    onNavigateResource={onNavigateResource}
  />;
}
