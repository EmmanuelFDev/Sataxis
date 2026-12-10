import { getBrowserFocusSnapshot, subscribeBrowserFocus } from '@/shared/query/browserQueryFocus';

export type RealtimeLeadershipState = 'inactive' | 'waiting' | 'leader' | 'releasing' | 'unsupported';

export interface RealtimeLeadershipSnapshot {
  tabId: string;
  state: RealtimeLeadershipState;
  leadershipCount: number;
  governedConnectionsStarted: number;
  operationalConnectionsStarted: number;
  reconciliations: number;
}

interface LeadershipMessage {
  type: 'focus-request' | 'leader-acquired' | 'leader-released';
  tabId: string;
}

export interface RealtimeTabLeadershipOptions {
  sessionScope: string;
  releaseResources: () => Promise<void>;
  handoffGraceMs?: number;
}

export interface RealtimeTabLeadership {
  dispose: () => void;
  getSnapshot: () => RealtimeLeadershipSnapshot;
  subscribe: (listener: () => void) => () => void;
  recordGovernedConnection: () => void;
  recordOperationalConnection: () => void;
  recordReconciliation: () => void;
}

type NavigatorWithOptionalLocks = Omit<Navigator, 'locks'> & {
  locks?: LockManager;
};

function isLeadershipMessage(value: unknown): value is LeadershipMessage {
  if (typeof value !== 'object' || value === null) return false;
  const candidate = value as Partial<LeadershipMessage>;
  return (candidate.type === 'focus-request'
      || candidate.type === 'leader-acquired'
      || candidate.type === 'leader-released')
    && typeof candidate.tabId === 'string';
}

export function createRealtimeTabLeadership(
  options: RealtimeTabLeadershipOptions,
): RealtimeTabLeadership {
  const tabId = crypto.randomUUID();
  const lockManager = (navigator as NavigatorWithOptionalLocks).locks;
  const lockName = `sataxis-realtime:${options.sessionScope}`;
  const channel = typeof BroadcastChannel === 'undefined'
    ? null
    : new BroadcastChannel(`sataxis-realtime-handoff:${options.sessionScope}`);
  const listeners = new Set<() => void>();
  const graceMs = options.handoffGraceMs ?? 450;
  let state: RealtimeLeadershipState = lockManager ? 'inactive' : 'unsupported';
  let leadershipCount = 0;
  let governedConnectionsStarted = 0;
  let operationalConnectionsStarted = 0;
  let reconciliations = 0;
  let disposed = false;
  let waitingController: AbortController | null = null;
  let releaseLock: (() => void) | null = null;
  let releaseTimer: ReturnType<typeof setTimeout> | null = null;

  const getSnapshot = (): RealtimeLeadershipSnapshot => ({
    tabId,
    state,
    leadershipCount,
    governedConnectionsStarted,
    operationalConnectionsStarted,
    reconciliations,
  });
  const publish = () => {
    listeners.forEach(listener => listener());
    if (import.meta.env.DEV) {
      window.dispatchEvent(new CustomEvent('sataxis:realtime-diagnostics', {
        detail: getSnapshot(),
      }));
    }
  };
  const setState = (next: RealtimeLeadershipState) => {
    if (state === next) return;
    state = next;
    publish();
  };
  const post = (type: LeadershipMessage['type']) => {
    channel?.postMessage({ type, tabId } satisfies LeadershipMessage);
  };
  const cancelRelease = () => {
    if (!releaseTimer) return;
    clearTimeout(releaseTimer);
    releaseTimer = null;
  };
  const releaseLeadership = async () => {
    if (state !== 'leader' || !releaseLock) return;
    cancelRelease();
    setState('releasing');
    await options.releaseResources();
    const resolve = releaseLock;
    releaseLock = null;
    resolve();
    post('leader-released');
    if (!disposed) setState('inactive');
  };
  const scheduleRelease = () => {
    if (state !== 'leader' || releaseTimer) return;
    releaseTimer = setTimeout(() => {
      releaseTimer = null;
      void releaseLeadership();
    }, graceMs);
  };
  const tryAcquire = () => {
    if (disposed || !lockManager || !getBrowserFocusSnapshot().focused
      || state === 'leader' || state === 'waiting' || state === 'releasing') return;
    const controller = new AbortController();
    waitingController = controller;
    setState('waiting');
    post('focus-request');
    void lockManager.request(lockName, { mode: 'exclusive', signal: controller.signal }, async () => {
      if (disposed || controller.signal.aborted || !getBrowserFocusSnapshot().focused) return;
      waitingController = null;
      leadershipCount += 1;
      setState('leader');
      post('leader-acquired');
      await new Promise<void>(resolve => { releaseLock = resolve; });
    }).catch(error => {
      if (!disposed && !(error instanceof DOMException && error.name === 'AbortError')) {
        console.warn('No se pudo coordinar la pestaña líder de tiempo real.');
      }
    }).finally(() => {
      if (waitingController === controller) waitingController = null;
      if (!disposed && state === 'waiting') setState('inactive');
    });
  };

  const unsubscribeFocus = subscribeBrowserFocus(next => {
    if (next.focused) {
      cancelRelease();
      tryAcquire();
    } else {
      waitingController?.abort();
      waitingController = null;
      if (state === 'waiting') setState('inactive');
      // Si el usuario cambia a otra aplicación no hay otra pestaña de SATAxis
      // que pueda recibir los eventos. El último líder conserva SignalR para
      // mantener la caché actualizada en segundo plano. Sólo un focus-request
      // de otra pestaña de la misma sesión inicia el traspaso.
    }
  });
  if (channel) {
    channel.onmessage = event => {
      if (!isLeadershipMessage(event.data) || event.data.tabId === tabId) return;
      if (event.data.type === 'focus-request') scheduleRelease();
    };
  }
  tryAcquire();

  return {
    dispose() {
      disposed = true;
      cancelRelease();
      waitingController?.abort();
      waitingController = null;
      unsubscribeFocus();
      void releaseLeadership().finally(() => channel?.close());
    },
    getSnapshot,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    recordGovernedConnection() { governedConnectionsStarted += 1; publish(); },
    recordOperationalConnection() { operationalConnectionsStarted += 1; publish(); },
    recordReconciliation() { reconciliations += 1; publish(); },
  };
}
