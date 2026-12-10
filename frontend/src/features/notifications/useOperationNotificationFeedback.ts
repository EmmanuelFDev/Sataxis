import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { isTrackedOperationToastTaskId } from '@/shared/governed-operations/governedOperationToastRegistry';
import { dismissNotification, notifyError, notifyWarning, type ToastAction } from '@/shared/hooks/useToastNotification';
import { notificationsApi } from './notificationsApi';
import type { OperationNotification } from './notificationTypes';

export function operationNotificationMessage(result: OperationNotification): string {
  const reference = (result.notification.event?.resource || result.notification.reference).trim();
  const resource = reference.length > 80 ? `${reference.slice(0, 79)}…` : reference;
  if (result.notification.kind === 'OrganizationalEvent') {
    return resource ? `${result.notification.title}: ${resource}.` : `${result.notification.title}.`;
  }
  const label = result.modelApplied
    ? { Failed: 'Trabajos derivados con errores', Rejected: 'Trabajos derivados rechazados', Cancelled: 'Trabajos derivados cancelados', Completed: 'Trabajos derivados finalizados' }[result.outcome]
    : { Failed: 'Operación fallida', Rejected: 'Solicitud rechazada', Cancelled: 'Operación cancelada', Completed: 'Operación finalizada' }[result.outcome];
  return resource ? `${label}: ${resource}.` : `${label}.`;
}

export function useOperationNotificationFeedback({ userId, serverTime, summaryUpdatedAt, open }: {
  userId: string | undefined;
  serverTime: string | undefined;
  summaryUpdatedAt: number;
  open: (id: string) => Promise<boolean>;
}) {
  const client = useQueryClient();
  const shown = useRef(new Set<string>());
  const ownedToasts = useRef(new Set<string>());
  const [watchedIds, setWatchedIds] = useState<string[]>([]);
  const [baseline, setBaseline] = useState<{ userId: string; after: string } | null>(null);
  const after = userId && baseline?.userId === userId ? baseline.after : null;
  const pendingIds = useRef(new Set<string>());
  const registerTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const terminalTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const resetBaseline = useCallback(() => {
    if (!serverTime || !userId) return;
    // Proyectar la hora confirmada del servidor evita usar el reloj local como autoridad.
    const elapsed = Math.max(0, Date.now() - summaryUpdatedAt);
    setBaseline(current => current?.userId === userId
      ? current
      : { userId, after: new Date(Date.parse(serverTime) + elapsed).toISOString() });
  }, [serverTime, summaryUpdatedAt, userId]);
  useEffect(() => { resetBaseline(); }, [resetBaseline]);
  useEffect(() => {
    shown.current.clear();
    pendingIds.current.clear();
    setWatchedIds([]);
    return () => {
      if (registerTimer.current) clearTimeout(registerTimer.current);
      if (terminalTimer.current) clearTimeout(terminalTimer.current);
      ownedToasts.current.forEach(id => dismissNotification(id));
      ownedToasts.current.clear();
    };
  }, [userId]);

  const watch = useCallback((operations: readonly GovernedOperationSummary[], terminalTaskIds: readonly string[] = []) => {
    if (terminalTaskIds.length) {
      if (terminalTimer.current) clearTimeout(terminalTimer.current);
      terminalTimer.current = setTimeout(() => {
        terminalTimer.current = null;
        void client.invalidateQueries({
          queryKey: [...DOMAIN_QUERIES.notifications.keys.operationResults, userId],
          refetchType: 'active',
        }, { cancelRefetch: false });
      }, 100);
    }
    const active = operations.filter(hasActiveGovernedOperationWork).map(operation => operation.taskId);
    if (!active.length) return;
    active.forEach(id => pendingIds.current.add(id));
    if (registerTimer.current) return;
    registerTimer.current = setTimeout(() => {
      registerTimer.current = null;
      setWatchedIds(previous => {
        const next = [...new Set([...previous, ...pendingIds.current])].sort();
        pendingIds.current.clear();
        return next.length === previous.length && next.every((id, index) => id === previous[index])
          ? previous
          : next;
      });
    }, 0);
  }, [client, userId]);

  const results = useQuery({
    ...DOMAIN_QUERIES.notifications.select,
    queryKey: [...DOMAIN_QUERIES.notifications.keys.operationResults, userId, watchedIds],
    queryFn: async ({ signal }) => {
      if (!after) return [];
      const batches: string[][] = [];
      for (let index = 0; index < watchedIds.length; index += 500) batches.push(watchedIds.slice(index, index + 500));
      return (await Promise.all(batches.map(batch => notificationsApi.operationResults(batch, after, signal)))).flat();
    },
    enabled: Boolean(userId && after && watchedIds.length),
    refetchOnReconnect: false,
    refetchOnWindowFocus: false,
  });
  useEffect(() => {
    const priority = { Failed: 0, Rejected: 1, Cancelled: 2, Completed: 3 };
    for (const result of [...(results.data ?? [])].sort((left, right) => priority[left.outcome] - priority[right.outcome])) {
      const notice = result.notification;
      const identity = `${userId}:${notice.id}`;
      if (shown.current.has(identity)) continue;
      shown.current.add(identity);
      if (document.visibilityState !== 'visible' || notice.isRead || notice.isArchived || result.outcome === 'Completed'
        || (!result.modelApplied && isTrackedOperationToastTaskId(result.taskId))
        || !after || Date.parse(notice.receivedAt) <= Date.parse(after)) continue;
      const toastId = `governed-result:${identity}`;
      ownedToasts.current.add(toastId);
      const action: ToastAction = {
        label: 'Ver resultado',
        onClick: async () => {
          if (await open(notice.id)) {
            dismissNotification(toastId);
            ownedToasts.current.delete(toastId);
          }
        },
      };
      const message = operationNotificationMessage(result);
      if (result.outcome === 'Failed') notifyError('', message, 5000, toastId, { presentation: 'toast' }, action);
      else notifyWarning(message, '', 5000, toastId, action);
    }
  }, [results.data, userId, open, after]);
  return watch;
}
