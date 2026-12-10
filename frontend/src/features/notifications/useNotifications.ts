import { useCallback } from 'react';
import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useAuth } from '@/features/auth/AuthContext';
import { notificationsApi } from './notificationsApi';
import type { NotificationFilter, NotificationListRequest } from './notificationTypes';

export function useNotificationPanel(filter: NotificationFilter, enabled: boolean) {
  const { currentSysUser } = useAuth();
  return useInfiniteQuery({
    ...DOMAIN_QUERIES.notifications.list,
    queryKey: [...DOMAIN_QUERIES.notifications.keys.list, currentSysUser?.id, filter], enabled: enabled && !!currentSysUser?.id,
    initialPageParam: undefined as string | undefined,
    queryFn: ({ signal, pageParam }) => notificationsApi.list({ ...filter, page: 1, pageSize: 25, cursor: pageParam }, true, signal),
    getNextPageParam: page => page.nextCursor ?? undefined,
  });
}
export function useNotificationHistory(request: NotificationListRequest) {
  const { currentSysUser } = useAuth();
  return useQuery({ ...DOMAIN_QUERIES.notifications.table, queryKey: [...DOMAIN_QUERIES.notifications.keys.table, currentSysUser?.id, request], queryFn: ({ signal }) => notificationsApi.list(request, false, signal), enabled: !!currentSysUser?.id });
}
export function useNotificationDetail(id: string | null, enabled = true) {
  const { currentSysUser } = useAuth();
  return useQuery({ ...DOMAIN_QUERIES.notifications.item, queryKey: [...DOMAIN_QUERIES.notifications.keys.item(id ?? ''), currentSysUser?.id], queryFn: ({ signal }) => notificationsApi.detail(id!, signal), enabled: enabled && !!id && !!currentSysUser?.id });
}
export function useRefreshNotifications() {
  const client = useQueryClient();
  return useCallback(() => {
    void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain });
    const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('sataxis-notifications');
    channel?.postMessage('refresh'); channel?.close();
  }, [client]);
}

export function useRefreshNotificationSummary() {
  const client = useQueryClient();
  return useCallback(() => {
    void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.summary });
    const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('sataxis-notifications');
    channel?.postMessage('summary'); channel?.close();
  }, [client]);
}
