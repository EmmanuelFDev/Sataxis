import type { InfiniteData, QueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { NotificationDetail, NotificationPage, NotificationSummary, UserNotification } from './notificationTypes';

// Un voto bloquea sólo su flujo. Un rechazo bloquea toda la propuesta.
export function applyAcceptedNotificationDecision(client: QueryClient, notice: UserNotification, approve: boolean, userId: string) {
  const matches = (item: UserNotification) => item.sourceType === notice.sourceType && item.sourceId === notice.sourceId
    && (!approve || item.approvalWorkflowId === notice.approvalWorkflowId);
  const update = (item: UserNotification): UserNotification => matches(item)
    ? { ...item, canApprove: false, canReject: false, requiresAction: false, isRead: item.id === notice.id || item.isRead }
    : item;
  const page = (current: NotificationPage): NotificationPage => ({ ...current, items: current.items.map(update) });
  const keys = DOMAIN_QUERIES.notifications.keys;
  client.setQueriesData<NotificationPage>({ queryKey: keys.table, predicate: query => query.queryKey[keys.table.length] === userId }, current => current && page(current));
  client.setQueriesData<InfiniteData<NotificationPage>>({ queryKey: keys.list, predicate: query => query.queryKey[keys.list.length] === userId }, current => current && ({ ...current, pages: current.pages.map(page) }));
  client.setQueriesData<NotificationSummary>({ queryKey: keys.summary, predicate: query => query.queryKey[keys.summary.length] === userId }, current => current && ({ ...current, recent: current.recent.map(update) }));
  client.setQueriesData<NotificationDetail>({ queryKey: keys.item('').slice(0, -1), predicate: query => query.queryKey[keys.item('').length] === userId }, current => {
    if (!current || !matches(current.notification)) return current;
    return {
      ...current,
      notification: update(current.notification),
      approvalFlow: current.approvalFlow && {
        ...current.approvalFlow,
        canApprove: false, canReject: false,
        currentUserDecision: approve ? 'Approved' : current.notification.approvalWorkflowId === notice.approvalWorkflowId ? 'Rejected' : current.approvalFlow.currentUserDecision,
        decisionBlockReason: approve ? 'Ya registraste tu aprobación en este flujo.' : 'La propuesta fue rechazada; ya no admite decisiones.',
      },
    };
  });
}
