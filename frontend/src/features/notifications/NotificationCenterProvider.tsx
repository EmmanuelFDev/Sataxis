import { createContext, useCallback, useContext, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useLocation } from 'react-router-dom';
import { useAuth } from '@/features/auth/AuthContext';
import { dismissNotification, notifyInformation } from '@/shared/hooks/useToastNotification';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notificationsApi } from './notificationsApi';
import { NotificationCenterDrawer } from './NotificationCenterDrawer';
import { useNotificationCenterNavigation } from './useNotificationCenterNavigation';
import { GovernedOperationFeedbackContext } from '@/shared/governed-operations/GovernedOperationFeedbackContext';
import { useOperationNotificationFeedback } from './useOperationNotificationFeedback';

interface NotificationCenterContext {
  isOpen: boolean;
  unread: number;
  arrivalSequence: number;
  historyDetailId: string | null;
  openHistoryDetail: (id: string) => void;
  closeHistoryDetail: () => void;
  open: () => void;
  detail: (id: string) => void;
}
const Center = createContext<NotificationCenterContext | null>(null);

export function NotificationCenterProvider({ children }: { children: ReactNode }) {
  const { currentSysUser, loginEventId } = useAuth();
  const userId = currentSysUser?.id;
  const client = useQueryClient();
  const navigation = useNotificationCenterNavigation(userId, loginEventId);
  const { isOpen: open, detailId } = navigation;
  const location = useLocation();
  const isHistoryDetail = location.pathname === '/notifications' && detailId !== null && navigation.presentation === 'historyModal';
  const [arrivalSequence, setArrivalSequence] = useState(0);
  const navigationGuard = useRef<(() => Promise<boolean>) | null>(null);
  const openFromToast = useRef<(id?: string) => Promise<boolean>>(async () => false);
  const openResultNotification = useCallback((id: string) => openFromToast.current(id), []);
  const registerNavigationGuard = useCallback((handler: (() => Promise<boolean>) | null) => { navigationGuard.current = handler; }, []);
  const previous = useRef<{ startedAt: string; ids: Set<string> } | null>(null);
  const summary = useQuery({
    ...DOMAIN_QUERIES.notifications.select,
    queryKey: [...DOMAIN_QUERIES.notifications.keys.summary, userId],
    queryFn: notificationsApi.summary, enabled: !!userId,
    // La conexión SignalR gobernada invalida este snapshot cuando el backend
    // informa un cambio real. HTTP sigue siendo la autoridad al montar,
    // recuperar la conexión o volver a enfocar la aplicación, sin sondeo fijo.
    refetchOnReconnect: true,
    refetchOnWindowFocus: false,
  });
  const watchOperations = useOperationNotificationFeedback({
    userId, serverTime: summary.data?.serverTime,
    summaryUpdatedAt: summary.dataUpdatedAt, open: openResultNotification,
  });
  useEffect(() => {
    previous.current = null;
    setArrivalSequence(0);
    const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('sataxis-notifications');
    if (channel) channel.onmessage = event => {
      const key = event.data === 'summary'
        ? DOMAIN_QUERIES.notifications.keys.summary
        : DOMAIN_QUERIES.notifications.keys.domain;
      void client.invalidateQueries({ queryKey: key });
    };
    return () => { channel?.close(); client.removeQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }); };
  }, [client, userId]);
  useEffect(() => {
    const data = summary.data;
    if (!data || !userId) return;
    if (loginEventId) {
      const key = `sataxis-notification-login:${userId}`;
      if (sessionStorage.getItem(key) !== loginEventId) {
        sessionStorage.setItem(key, loginEventId);
        const toastId = `${key}:${loginEventId}`;
        if (data.unreadCount > 0) notifyInformation(
          data.unreadCount === 1 ? 'Tienes 1 aviso pendiente de leer.' : `Tienes ${data.unreadCount} avisos pendientes de leer.`,
          '', 5000, toastId, {
          label: 'Haz click aquí para visualizar las notificaciones',
          onClick: async () => { if (await openFromToast.current()) dismissNotification(toastId); },
        },
        );
      }
    }
    if (open && detailId) void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.item(detailId) });
    const before = previous.current;
    const ids = before?.ids ?? new Set<string>();
    const newItems = before ? data.recent.filter(item => !ids.has(item.id)
      && Date.parse(item.receivedAt) > Date.parse(before.startedAt) && !item.isRead && !item.isArchived) : [];
    data.recent.forEach(item => ids.add(item.id));
    previous.current = { startedAt: before?.startedAt ?? data.serverTime, ids };
    if (!before || document.visibilityState !== 'visible') return;
    if (newItems.length) setArrivalSequence(value => value + 1);
  }, [summary.data, userId, loginEventId, client, open, detailId]);
  async function show(id: string | null, presentation: 'drawer' | 'historyModal' = 'drawer') {
    if (open && navigationGuard.current && !await navigationGuard.current()) return false;
    navigation.show(id, presentation);
    // La lista se consulta al abrir. Sus contadores deben corresponder a esa
    // misma lectura, aunque el resumen todavía esté dentro de su ventana de foco.
    void client.invalidateQueries({ queryKey: [...DOMAIN_QUERIES.notifications.keys.summary, userId] });
    return true;
  }
  // El toast puede seguir visible después de abrir un detalle con cambios pendientes.
  useLayoutEffect(() => { openFromToast.current = id => show(id ?? null); });
  return <Center.Provider value={{
    isOpen: open, unread: summary.isError ? 0 : summary.data?.unreadCount ?? 0, arrivalSequence,
    historyDetailId: isHistoryDetail ? detailId : null,
    openHistoryDetail: id => { void show(id, 'historyModal'); }, closeHistoryDetail: navigation.back,
    open: () => show(null), detail: id => { void show(id); }
  }}>
    <GovernedOperationFeedbackContext.Provider value={watchOperations}>{children}</GovernedOperationFeedbackContext.Provider>
    <NotificationCenterDrawer key={userId ?? 'signed-out'} open={open && !isHistoryDetail}
      onOpenChange={value => { if (value) void show(null); else navigation.close(); }}
      detailId={isHistoryDetail ? null : detailId}
      onDetailChange={id => { if (id) void show(id); else navigation.back(); }}
      unreadCount={summary.isError ? 0 : summary.data?.unreadCount ?? 0}
      actionRequiredCount={summary.isError ? 0 : summary.data?.actionRequiredCount ?? 0}
      archivedCount={summary.isError ? 0 : summary.data?.archivedCount ?? 0}
      registerNavigationGuard={registerNavigationGuard} />
  </Center.Provider>;
}
export function useNotificationCenter() {
  const value = useContext(Center);
  if (!value) throw new Error('El centro de notificaciones no está disponible.');
  return value;
}
