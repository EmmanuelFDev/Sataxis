import { useLocation, useNavigate } from 'react-router-dom';
import { useCallback, useRef } from 'react';
import { notificationIdFromSearch } from './notificationLinks';

interface NotificationCenterHistory {
  userId: string;
  loginEventId: string | null;
  detailId: string | null;
  depth: 1 | 2;
  presentation?: 'drawer' | 'historyModal';
}

interface NotificationCenterLocationState {
  notificationCenter?: NotificationCenterHistory;
}

export function useNotificationCenterNavigation(userId: string | undefined, loginEventId: string | null) {
  const location = useLocation();
  const navigate = useNavigate();
  const state = location.state as NotificationCenterLocationState | null;
  const entry = state?.notificationCenter;
  const current = userId && entry?.userId === userId && entry.loginEventId === loginEventId ? entry : null;
  const linkedId = userId && location.pathname === '/notifications' ? notificationIdFromSearch(location.search) : null;
  const detailId = linkedId ?? current?.detailId ?? null;
  // El contenedor de la ficha puede conservar su manejador inicial de cierre.
  // Ese manejador debe consultar la navegación vigente, no el estado al montar.
  const backAction = useRef<() => void>(() => {});
  const closeAction = useRef<() => void>(() => {});
  backAction.current = () => { if (linkedId || current?.presentation === 'historyModal') clearLinkedDetail(); else if (current) navigate(-1); };
  closeAction.current = () => { if (linkedId || current?.presentation === 'historyModal') clearLinkedDetail(); else if (current) navigate(-current.depth); };
  const back = useCallback(() => backAction.current(), []);
  const close = useCallback(() => closeAction.current(), []);

  function clearLinkedDetail() {
    const search = new URLSearchParams(location.search);
    search.delete('notice');
    navigate({ pathname: location.pathname, search: search.toString(), hash: location.hash }, {
      state: { ...location.state, notificationCenter: undefined }, replace: true,
    });
  }

  function show(detailId: string | null, presentation: 'drawer' | 'historyModal' = 'drawer') {
    if (userId && detailId && presentation === 'historyModal' && location.pathname === '/notifications') {
      if (linkedId === detailId) return;
      const search = new URLSearchParams(location.search);
      search.set('notice', detailId);
      navigate({ pathname: location.pathname, search: search.toString(), hash: location.hash }, {
        state: { ...location.state, notificationCenter: undefined }, replace: !!linkedId,
      });
      return;
    }
    if (!userId || current && current.detailId === detailId && (current.presentation ?? 'drawer') === presentation) return;
    if (current?.detailId && detailId === null && current.depth === 2) {
      navigate(-1);
      return;
    }
    if (!detailId && linkedId && !current) { clearLinkedDetail(); return; }
    const next: NotificationCenterHistory = {
      userId, loginEventId, detailId, presentation,
      depth: current?.detailId === null && detailId !== null ? 2 : current?.depth ?? 1,
    };
    const search = new URLSearchParams(location.search);
    if (presentation === 'historyModal' && detailId && location.pathname === '/notifications') search.set('notice', detailId);
    else search.delete('notice');
    navigate({ pathname: location.pathname, search: search.toString(), hash: location.hash }, {
      state: { ...location.state, notificationCenter: next },
      replace: !!current?.detailId,
    });
  }

  return {
    isOpen: !!current || !!linkedId,
    detailId,
    presentation: linkedId ? 'historyModal' : current?.presentation ?? 'drawer',
    show,
    back,
    close,
  };
}
