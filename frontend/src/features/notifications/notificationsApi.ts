import { api } from '@/services/api';
import type { NotificationBulkRequest, NotificationBulkResult, NotificationDetail, NotificationListRequest, NotificationPage, NotificationSummary, OperationNotification, UserNotification } from './notificationTypes';

function query(request: NotificationListRequest) {
  const value = new URLSearchParams({ search: request.search, read: request.read, kind: request.kind, severity: request.severity, archived: String(request.archived), requiresAction: String(request.requiresAction), page: String(request.page), pageSize: String(request.pageSize) });
  if (request.cursor) value.set('cursor', request.cursor);
  if (request.sortBy) value.set('sortBy', request.sortBy);
  if (request.sortDir) value.set('sortDir', request.sortDir);
  return value;
}
export const notificationsApi = {
  eventLink: (id: string, signal?: AbortSignal) => api.raw<{ notificationId: string | null }>(`/api/mynotifications/events/${id}/link`, { signal }),
  list: (request: NotificationListRequest, incremental: boolean, signal?: AbortSignal) => api.raw<NotificationPage>(`/api/mynotifications/${incremental ? 'inbox' : 'history'}?${query(request)}`, { signal: signal }),
  summary: () => api.raw<NotificationSummary>('/api/mynotifications/summary'),
  operationResults: (taskIds: readonly string[], receivedAfter: string, signal?: AbortSignal) => api.raw<OperationNotification[]>('/api/mynotifications/operationresults', {
    method: 'POST', body: JSON.stringify({ taskIds, receivedAfter }), signal: signal, query: true,
  }),
  detail: (id: string, signal?: AbortSignal) => api.raw<NotificationDetail>(`/api/mynotifications/${id}`, { signal: signal }),
  state: (id: string, value: boolean, archive: boolean) => api.raw<UserNotification>(`/api/mynotifications/${id}/${archive ? 'archive' : 'read'}`, { method: 'POST', body: JSON.stringify({ value }) }),
  bulk: (request: NotificationBulkRequest) => api.post<NotificationBulkResult>('/api/mynotifications/bulk', request),
  bulkStatus: (id: string) => api.raw<NotificationBulkResult>(`/api/mynotifications/bulk/${id}`),
};
