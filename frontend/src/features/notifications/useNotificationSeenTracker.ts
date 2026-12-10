import { useCallback, useEffect, useRef } from 'react';
import { useQueryClient, type InfiniteData, type QueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { notificationsApi } from './notificationsApi';
import type { NotificationPage } from './notificationTypes';
import { useRefreshNotificationSummary } from './useNotifications';

const visibleRatio = 0.6;
const seenDwellMs = 1500;
interface NotificationSeenTrackerOptions {
  enabled: boolean;
  sessionActive: boolean;
  root: HTMLElement | null;
  unreadIds: readonly string[];
  excludedIds?: readonly string[];
  onSeen?: (ids: readonly string[]) => void;
  onSeenConfirmed?: (ids: readonly string[]) => void;
  onSeenRejected?: (ids: readonly string[]) => void;
}

function markCachedRowsRead(client: QueryClient, ids: readonly string[]) {
  const idSet = new Set(ids);
  client.setQueriesData<InfiniteData<NotificationPage>>(
    { queryKey: DOMAIN_QUERIES.notifications.keys.list },
    current => current ? {
      ...current,
      pages: current.pages.map(page => ({
        ...page,
        items: page.items.map(item => idSet.has(item.id)
          ? { ...item, isRead: true, readAt: item.readAt ?? new Date().toISOString() }
          : item),
      })),
    } : current,
  );
}

function markCachedRowsUnread(client: QueryClient, ids: readonly string[]) {
  const idSet = new Set(ids);
  client.setQueriesData<InfiniteData<NotificationPage>>(
    { queryKey: DOMAIN_QUERIES.notifications.keys.list },
    current => current ? {
      ...current,
      pages: current.pages.map(page => ({
        ...page,
        items: page.items.map(item => idSet.has(item.id)
          ? { ...item, isRead: false, readAt: null }
          : item),
      })),
    } : current,
  );
}

/**
 * Confirma lectura apenas el aviso queda mayormente visible.
 * Mantiene el lote silencioso y estable en pantalla: actualiza las filas ya
 * cargadas sin volver a consultar el listado (especialmente importante en el
 * tab "Sin leer", donde un refetch produciría una cascada de filas nuevas).
 */
export function useNotificationSeenTracker({
  enabled, sessionActive, root, unreadIds, excludedIds = [], onSeen, onSeenConfirmed, onSeenRejected,
}: NotificationSeenTrackerOptions) {
  const client = useQueryClient();
  const refreshSummary = useRefreshNotificationSummary();
  const collectedIds = useRef(new Set<string>());
  const wasSessionActive = useRef(false);
  const unreadKey = unreadIds.join('\u001f');
  const excludedKey = excludedIds.join('\u001f');

  const submitCollected = useCallback(async (ids: readonly string[]) => {
    if (!ids.length) return;
    const operationId = crypto.randomUUID();
    try {
      let result;
      try {
        result = await notificationsApi.bulk({ operationId, action: 'Read', ids: [...ids] });
      } catch {
        result = await notificationsApi.bulkStatus(operationId);
      }
      if (!result.isCompleted) {
        markCachedRowsUnread(client, ids);
        onSeenRejected?.(ids);
        return;
      }
      markCachedRowsRead(client, ids);
      onSeenConfirmed?.(ids);
      // Mientras el drawer está abierto preservamos las filas para evitar que
      // el tab "Sin leer" salte. Al cerrar/desmontar, el lote se confirma y la
      // siguiente apertura debe reconstruir el conjunto desde el servidor.
      void client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.list });
      refreshSummary();
    } catch {
      // La lectura automática es silenciosa. Si no pudo confirmarse, el
      // servidor sigue siendo la fuente de verdad y el aviso queda pendiente.
      markCachedRowsUnread(client, ids);
      onSeenRejected?.(ids);
    }
  }, [client, onSeenConfirmed, onSeenRejected, refreshSummary]);
  const submitCollectedRef = useRef(submitCollected);
  submitCollectedRef.current = submitCollected;

  useEffect(() => {
    const wasActive = wasSessionActive.current;
    wasSessionActive.current = sessionActive;
    if (sessionActive && !wasActive) {
      collectedIds.current.clear();
      return;
    }
    if (!sessionActive && wasActive) {
      const ids = [...collectedIds.current];
      collectedIds.current.clear();
      void submitCollected(ids);
    }
  }, [sessionActive, submitCollected]);

  useEffect(() => () => {
    const ids = [...collectedIds.current];
    collectedIds.current.clear();
    void submitCollectedRef.current(ids);
  }, []);

  useEffect(() => {
    if (!excludedKey) return;
    excludedKey.split('\u001f').forEach(id => collectedIds.current.delete(id));
  }, [excludedKey]);

  useEffect(() => {
    if (!enabled || !root || !unreadIds.length || typeof IntersectionObserver === 'undefined') return;

    const excluded = new Set(excludedKey ? excludedKey.split('\u001f') : []);
    const eligibleIds = new Set(unreadIds.filter(id => !collectedIds.current.has(id) && !excluded.has(id)));
    if (!eligibleIds.size) return;

    const enqueue = (ids: readonly string[]) => {
      const freshIds = ids.filter(id => !collectedIds.current.has(id) && !excluded.has(id));
      if (!freshIds.length) return;
      freshIds.forEach(id => collectedIds.current.add(id));
      markCachedRowsRead(client, freshIds);
      onSeen?.(freshIds);
    };

    const dwellTimers = new Map<string, ReturnType<typeof setTimeout>>();
    let observedElements = new Set<HTMLElement>();
    const observer = new IntersectionObserver(() => scanVisible(), { root, threshold: [0, visibleRatio, 1] });

    const cancelDwell = (id: string) => {
      const timer = dwellTimers.get(id);
      if (timer) clearTimeout(timer);
      dwellTimers.delete(id);
    };
    const scheduleSeen = (id: string) => {
      if (dwellTimers.has(id) || collectedIds.current.has(id) || excluded.has(id)) return;
      dwellTimers.set(id, setTimeout(() => {
        dwellTimers.delete(id);
        const element = root.querySelector<HTMLElement>(`[data-notification-id="${CSS.escape(id)}"][data-notification-unread="true"]`);
        if (!element) return;
        const rootRect = root.getBoundingClientRect();
        const rect = element.getBoundingClientRect();
        const visibleHeight = Math.max(0, Math.min(rect.bottom, rootRect.bottom) - Math.max(rect.top, rootRect.top));
        const ratio = rect.height > 0 ? visibleHeight / rect.height : 0;
        if (ratio >= visibleRatio) enqueue([id]);
      }, seenDwellMs));
    };

    // La consulta se repite en cada escaneo. El contenido activo de Tabs y el
    // portal del drawer pueden terminar de montarse después del primer effect;
    // conservar una lista inicial dejaba filas sin observar hasta cambiar de tab.
    const scanVisible = () => {
      const rootRect = root.getBoundingClientRect();
      const elements = [...root.querySelectorAll<HTMLElement>('[data-notification-id][data-notification-unread="true"]')];
      const currentElements = new Set(elements);
      observedElements.forEach(element => {
        if (!currentElements.has(element)) observer.unobserve(element);
      });
      elements.forEach(element => {
        if (!observedElements.has(element)) observer.observe(element);
      });
      observedElements = currentElements;

      const visibleIds = new Set(elements.flatMap(element => {
        const id = element.dataset.notificationId;
        const rect = element.getBoundingClientRect();
        const visibleHeight = Math.max(0, Math.min(rect.bottom, rootRect.bottom) - Math.max(rect.top, rootRect.top));
        const ratio = rect.height > 0 ? visibleHeight / rect.height : 0;
        return id && eligibleIds.has(id) && ratio >= visibleRatio ? [id] : [];
      }));
      visibleIds.forEach(scheduleSeen);
      dwellTimers.forEach((_timer, id) => {
        if (!visibleIds.has(id)) cancelDwell(id);
      });
    };

    scanVisible();
    const frame = requestAnimationFrame(scanVisible);
    const settled = setTimeout(scanVisible, 350);
    root.addEventListener('scroll', scanVisible, { passive: true });
    const mutationObserver = new MutationObserver(scanVisible);
    mutationObserver.observe(root, { childList: true, subtree: true });
    const resizeObserver = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(scanVisible);
    resizeObserver?.observe(root);

    return () => {
      observer.disconnect();
      mutationObserver.disconnect();
      resizeObserver?.disconnect();
      root.removeEventListener('scroll', scanVisible);
      dwellTimers.forEach(timer => clearTimeout(timer));
      cancelAnimationFrame(frame);
      clearTimeout(settled);
    };
  }, [client, enabled, excludedKey, onSeen, root, unreadKey]);
}
