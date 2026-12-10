import { isOrganizationCatalogQueryKey } from '../utils/invalidateOrganizationCatalogs';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { useQueryClient } from '@tanstack/react-query';
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { getApiBaseUrl, getToken, notifyUnauthorized } from '@/services/api';
import { useAuth } from '@/features/auth/AuthContext';
import type {
  ExecutionQueueItemLog,
  ExecutionQueueProgressUpdate,
  QueueMetrics,
} from '@/features/worker-operations/workerOperationsTypes';
import type { ExecutionQueueItemDto } from '@/features/worker-operations/api/workerOperations.dto';
import {
  governedOperationSignalRDelay,
  isGovernedOperationQuery,
} from './governedOperationQuery';
import {
  reconcileGovernedOperationsDelta,
  applyGovernedOperationsResolution,
  governedOperationsDeltaSchema,
  type GovernedOperationsDelta,
  type GovernedOperationRealtimeChange,
  type GovernedOperationsReconciliationOptions,
} from './governedOperationsRealtimeReconciler';
import { DOMAIN_QUERIES } from '../constants/queryKeys';
import {
  createRealtimeTabLeadership,
  type RealtimeLeadershipState,
  type RealtimeTabLeadership,
} from './realtimeTabLeadership';
import { useRealtimeSessionScope } from './useRealtimeSessionScope';
import {
  getBrowserFocusSnapshot,
  subscribeBrowserFocus,
} from '@/shared/query/browserQueryFocus';
import {
  createGovernedRealtimeTabSync,
  type GovernedRealtimeTabSync,
} from './governedRealtimeTabSync';

// La reconciliación selectiva sólo agrupa señales de la misma ráfaga. El
// throttle de dos segundos se conserva para recuperaciones amplias, no para
// estados por ID que deben verse inmediatamente en todas las pestañas.
const governedDeltaBatchMs = 50;

export interface NotificationsChanged {
  cursor: number;
}

export interface ExecutionQueueRealtimeHandlers {
  queueMetrics?: (payload: QueueMetrics) => void;
  queueJobs?: (payload: unknown) => void;
  executionQueueJobsChanged?: (payload: ExecutionQueueItemDto[]) => void;
  executionQueueProgressChanged?: (payload: ExecutionQueueProgressUpdate) => void;
  executionQueueItemLogsChanged?: (payload: ExecutionQueueItemLog[]) => void;
  governedOperationsDelta?: (payload: GovernedOperationsDelta) => void;
  notificationsChanged?: (payload: NotificationsChanged) => void;
  reconnecting?: () => void;
  reconnected?: () => void;
  closed?: () => void;
}

type Subscribe = (handlers: ExecutionQueueRealtimeHandlers) => () => void;

interface DeferredChange {
  cursor: number;
  change: GovernedOperationRealtimeChange;
  requiresRefresh?: boolean;
}

const noSubscription: Subscribe = () => () => undefined;
interface ExecutionQueueRealtimeContextValue {
  subscribe: Subscribe;
  governedConnected: boolean;
  operationalConnected: boolean;
}

const ExecutionQueueRealtimeContext = createContext<ExecutionQueueRealtimeContextValue>({
  subscribe: noSubscription,
  governedConnected: false,
  operationalConnected: false,
});

function authenticationStatusCode(error: unknown): 401 | 403 | null {
  if (typeof error !== 'object' || error === null) return null;
  if ('statusCode' in error && (error.statusCode === 401 || error.statusCode === 403))
    return error.statusCode;
  // SignalR envuelve HttpError al negociar y sólo conserva el estado en el mensaje.
  if (!('errorType' in error) || error.errorType !== 'FailedToNegotiateWithServerError'
    || !('message' in error) || typeof error.message !== 'string') return null;
  const match = error.message.match(/(?:Status code|Unexpected status code returned from negotiate) '(401|403)'$/);
  return match ? Number(match[1]) as 401 | 403 : null;
}

function isAuthenticationFailure(error: unknown): boolean {
  return authenticationStatusCode(error) !== null;
}

function reportRealtimeFailure(channel: string, phase: string, error: unknown) {
  const knownAuthStatus = authenticationStatusCode(error);
  const status = knownAuthStatus !== null ? `HTTP ${knownAuthStatus}`
    : typeof error === 'object' && error !== null && 'statusCode' in error
      && typeof error.statusCode === 'number' ? `HTTP ${error.statusCode}` : 'sin código HTTP';
  console.warn(`La conexión en tiempo real del canal ${channel} falló durante ${phase} (${status}).`);
}

export function ExecutionQueueRealtimeProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const { currentSysUser, sessionExpired, loginEventId } = useAuth();
  const authenticatedUserId = currentSysUser?.id;
  const sessionScope = useRealtimeSessionScope(authenticatedUserId, sessionExpired,
    currentSysUser?.directoryAuthorizationSessionId, currentSysUser?.resourcePermissionKeys);
  const connectionHistory = useRef({ scope: sessionScope, governed: false, operational: false,
    initialFocus: getBrowserFocusSnapshot() });
  if (connectionHistory.current.scope !== sessionScope) {
    connectionHistory.current = { scope: sessionScope, governed: false, operational: false,
      initialFocus: getBrowserFocusSnapshot() };
  }
  const subscribers = useRef(new Set<ExecutionQueueRealtimeHandlers>());
  const refreshTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const deltaTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const pendingGovernedChanges = useRef(new Map<string, GovernedOperationsDelta['changes'][number]>());
  const pendingGovernedCursor = useRef(0);
  const pendingGovernedStreamId = useRef<string | undefined>(undefined);
  const governedGeneration = useRef(0);
  const deferredGovernedChanges = useRef(new Map<
    string,
    Map<string, DeferredChange>
  >());
  const deferredFlusher = useRef<(queryHash: string) => void>(() => {});
  const governedReconciliationChain = useRef<Promise<void>>(Promise.resolve());
  const notificationRefreshTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const lastGovernedRefreshAt = useRef<number | null>(null);
  const lastNotificationRefreshAt = useRef<number | null>(null);
  const lastGovernedCursor = useRef(0);
  const lastGovernedStreamId = useRef<string | undefined>(undefined);
  const lastNotificationCursor = useRef(0);
  const leadership = useRef<RealtimeTabLeadership | null>(null);
  const governedTabSync = useRef<GovernedRealtimeTabSync | null>(null);
  const governedStop = useRef<() => Promise<void>>(async () => undefined);
  const operationalStop = useRef<() => Promise<void>>(async () => undefined);
  const [hasOperationalSubscribers, setHasOperationalSubscribers] = useState(false);
  const [leadershipState, setLeadershipState] = useState<RealtimeLeadershipState>('inactive');
  const [governedConnected, setGovernedConnected] = useState(false);
  const [operationalConnected, setOperationalConnected] = useState(false);

  const recordDeferredChange = useCallback<NonNullable<GovernedOperationsReconciliationOptions['onDeferred']>>(
    (queryHash, change, cursor, requiresRefresh) => {
      const deferred = deferredGovernedChanges.current.get(queryHash) ?? new Map<string, DeferredChange>();
      const key = `${change.operationId ?? ''}:${change.entityType}:${change.entityId ?? ''}:${change.changeKind}`;
      const previous = deferred.get(key);
      deferred.set(key, { cursor: Math.max(cursor, previous?.cursor ?? 0),
        change: !previous || cursor >= previous.cursor ? change : previous.change,
        requiresRefresh: requiresRefresh || previous?.requiresRefresh });
      deferredGovernedChanges.current.set(queryHash, deferred);
      queueMicrotask(() => {
        if (getBrowserFocusSnapshot().focused && queryClient.getQueryCache().get(queryHash)?.isActive()) {
          deferredFlusher.current(queryHash);
        }
      });
    }, [queryClient],
  );

  const handleAuthenticationFailure = useCallback((error: unknown, rejectedToken: string | null) => {
    if (authenticationStatusCode(error) === 401)
      notifyUnauthorized(rejectedToken);
  }, []);

  const notify = useCallback((event: keyof ExecutionQueueRealtimeHandlers, payload?: unknown) => {
    for (const handlers of subscribers.current) {
      const handler = handlers[event] as ((value?: unknown) => void) | undefined;
      handler?.(payload);
    }
  }, []);

  const scheduleGovernedRefresh = useCallback(() => {
    pendingGovernedChanges.current.clear();
    pendingGovernedCursor.current = 0;
    if (deltaTimer.current) {
      clearTimeout(deltaTimer.current);
      deltaTimer.current = null;
    }
    if (refreshTimer.current) return;
    const delay = governedOperationSignalRDelay(
      lastGovernedRefreshAt.current,
      Date.now(),
    );
    refreshTimer.current = setTimeout(() => {
      refreshTimer.current = null;
      lastGovernedRefreshAt.current = Date.now();
      void queryClient.invalidateQueries({
        predicate: query => isGovernedOperationQuery(query)
          || isOrganizationCatalogQueryKey(query.queryKey),
        refetchType: 'active',
      });
    }, delay);
  }, [queryClient]);

  const enqueueGovernedReconciliation = useCallback((
    delta: GovernedOperationsDelta,
    options: GovernedOperationsReconciliationOptions,
  ) => {
    const generation = governedGeneration.current;
    const run = governedReconciliationChain.current.then(async () => {
      if (generation !== governedGeneration.current) return;
      const resolution = await reconcileGovernedOperationsDelta(queryClient, delta, {
        ...options, isCurrent: () => generation === governedGeneration.current,
      });
      if (generation === governedGeneration.current) governedTabSync.current?.publishResolution(resolution);
    });
    governedReconciliationChain.current = run.catch(() => {
      console.warn('No se pudo reconciliar el estado gobernado recibido en tiempo real.');
    });
  }, [queryClient]);

  const scheduleGovernedDelta = useCallback((payload: GovernedOperationsDelta) => {
    if (refreshTimer.current) return;
    payload.changes.forEach(change => pendingGovernedChanges.current.set(
      `${change.operationId ?? ''}:${change.entityType}:${change.entityId ?? ''}:${change.changeKind}`,
      change,
    ));
    pendingGovernedCursor.current = Math.max(pendingGovernedCursor.current, payload.cursor);
    pendingGovernedStreamId.current = payload.streamId;
    if (deltaTimer.current) return;
    deltaTimer.current = setTimeout(() => {
      deltaTimer.current = null;
      lastGovernedRefreshAt.current = Date.now();
      const changes = [...pendingGovernedChanges.current.values()];
      const cursor = pendingGovernedCursor.current;
      const streamId = pendingGovernedStreamId.current;
      pendingGovernedChanges.current.clear();
      pendingGovernedCursor.current = 0;
      enqueueGovernedReconciliation(
        { streamId, cursor, changes },
        {
          activeOnly: true,
          deferAll: !getBrowserFocusSnapshot().focused,
          onDeferred: recordDeferredChange,
        },
      );
    }, governedDeltaBatchMs);
  }, [enqueueGovernedReconciliation, recordDeferredChange]);

  const consumePendingTabDeltas = useCallback(() => {
    const pending = governedTabSync.current?.consumePending();
    if (pending) scheduleGovernedDelta(pending);
  }, [scheduleGovernedDelta]);

  const flushDeferredQuery = useCallback((queryHash: string) => {
    const deferred = deferredGovernedChanges.current.get(queryHash);
    if (!deferred?.size) return;
    deferredGovernedChanges.current.delete(queryHash);
    const values = [...deferred.values()];
    if (values.some(value => value.requiresRefresh)) {
      void queryClient.invalidateQueries({ predicate: query => query.queryHash === queryHash, refetchType: 'active' });
      return;
    }
    enqueueGovernedReconciliation(
      {
        streamId: pendingGovernedStreamId.current,
        cursor: Math.max(...values.map(value => value.cursor)),
        changes: values.map(value => value.change),
      },
      { queryHashes: new Set([queryHash]) },
    );
  }, [enqueueGovernedReconciliation, queryClient]);
  deferredFlusher.current = flushDeferredQuery;

  const flushDeferredActiveQueries = useCallback(() => {
    if (!getBrowserFocusSnapshot().focused) return;
    for (const queryHash of deferredGovernedChanges.current.keys()) {
      const query = queryClient.getQueryCache().get(queryHash);
      if (query?.isActive()) flushDeferredQuery(queryHash);
    }
  }, [flushDeferredQuery, queryClient]);

  const scheduleNotificationRefresh = useCallback(() => {
    if (notificationRefreshTimer.current) return;
    const delay = governedOperationSignalRDelay(
      lastNotificationRefreshAt.current,
      Date.now(),
    );
    notificationRefreshTimer.current = setTimeout(() => {
      notificationRefreshTimer.current = null;
      lastNotificationRefreshAt.current = Date.now();
      void queryClient.invalidateQueries({
        queryKey: DOMAIN_QUERIES.notifications.keys.domain,
        refetchType: 'active',
      });
    }, delay);
  }, [queryClient]);

  const releaseRealtimeConnections = useCallback(async () => {
    await Promise.all([governedStop.current(), operationalStop.current()]);
  }, []);

  useEffect(() => {
    setLeadershipState('inactive');
    if (!sessionScope || sessionExpired) return;
    const coordinator = createRealtimeTabLeadership({
      sessionScope,
      releaseResources: releaseRealtimeConnections,
    });
    leadership.current = coordinator;
    const publishState = () => setLeadershipState(coordinator.getSnapshot().state);
    publishState();
    const unsubscribe = coordinator.subscribe(publishState);
    return () => {
      unsubscribe();
      coordinator.dispose();
      if (leadership.current === coordinator) leadership.current = null;
    };
  }, [releaseRealtimeConnections, sessionExpired, sessionScope]);

  useEffect(() => {
    governedTabSync.current?.dispose();
    governedTabSync.current = null;
    if (!sessionScope || sessionExpired) return;
    const sync = createGovernedRealtimeTabSync(sessionScope);
    governedTabSync.current = sync;
    const unsubscribeRecovery = sync.subscribeRecovery(() => {
      governedGeneration.current += 1;
      deferredGovernedChanges.current.clear();
      scheduleGovernedRefresh();
    });
    const unsubscribe = sync.subscribe(() => {
      // El socket puede seguir unos milisegundos en la pestaña que está
      // entregando el liderazgo. La pestaña visible debe poder resolver el
      // delta desde el journal aun antes de adquirir el lock; de lo contrario
      // el líder oculto lo difiere y ninguna caché publica la resolución.
      if (getBrowserFocusSnapshot().focused) consumePendingTabDeltas();
    });
    const unsubscribeResolution = sync.subscribeResolution(resolution => {
      applyGovernedOperationsResolution(queryClient, resolution, {
        activeOnly: true,
        deferAll: !getBrowserFocusSnapshot().focused,
        onDeferred: recordDeferredChange,
      });
    });
    return () => {
      unsubscribe();
      unsubscribeResolution();
      unsubscribeRecovery();
      governedGeneration.current += 1;
      deferredGovernedChanges.current.clear();
      sync.dispose();
      if (governedTabSync.current === sync) governedTabSync.current = null;
    };
  }, [consumePendingTabDeltas, queryClient, recordDeferredChange, scheduleGovernedRefresh, sessionExpired, sessionScope]);

  useEffect(() => {
    if (leadershipState === 'leader') consumePendingTabDeltas();
  }, [consumePendingTabDeltas, leadershipState]);

  useEffect(() => subscribeBrowserFocus(snapshot => {
    if (!snapshot.focused) return;
    governedTabSync.current?.replayPendingResolutions();
    consumePendingTabDeltas();
    flushDeferredActiveQueries();
  }), [consumePendingTabDeltas, flushDeferredActiveQueries]);

  useEffect(() => queryClient.getQueryCache().subscribe(event => {
    const queryHash = event.query.queryHash;
    if (event.type === 'removed') {
      deferredGovernedChanges.current.delete(queryHash);
      return;
    }
    if (event.type !== 'observerAdded') return;
    if (getBrowserFocusSnapshot().focused) flushDeferredQuery(queryHash);
  }), [flushDeferredQuery, queryClient]);

  const subscribe = useCallback<Subscribe>((handlers) => {
    subscribers.current.add(handlers);
    setHasOperationalSubscribers(true);
    return () => {
      subscribers.current.delete(handlers);
      setHasOperationalSubscribers(subscribers.current.size > 0);
    };
  }, []);

  useEffect(() => {
    setGovernedConnected(false);
    if (!authenticatedUserId || sessionExpired || !['leader', 'unsupported'].includes(leadershipState)) return;
    // La recuperación renueva sólo el canal; los formularios hijos conservan su borrador.
    let disposed = false;
    let connection: ReturnType<HubConnectionBuilder['build']> | null = null;
    let connectionToken = getToken();
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let retryDelayMs = 2_000;

    const stopConnection = async () => {
      disposed = true;
      if (retryTimer) clearTimeout(retryTimer);
      retryTimer = null;
      const current = connection;
      connection = null;
      setGovernedConnected(false);
      if (current) await current.stop().catch(() => undefined);
    };
    governedStop.current = stopConnection;

    const scheduleReconnect = () => {
      if (disposed || retryTimer) return;
      const delay = retryDelayMs;
      retryDelayMs = Math.min(retryDelayMs * 2, 30_000);
      retryTimer = setTimeout(() => {
        retryTimer = null;
        void connect();
      }, delay);
    };

    async function connect() {
      try {
        const baseUrl = await getApiBaseUrl();
        if (disposed) return;
        const nextConnection = new HubConnectionBuilder()
          .withUrl(`${baseUrl}/api/hubs/governedoperations`, {
            accessTokenFactory: () => { connectionToken = getToken(); return connectionToken ?? ''; },
          })
          .withAutomaticReconnect()
          .configureLogging(LogLevel.None)
          .build();
        connection = nextConnection;
        // Los cursores del servidor pueden empezar de nuevo después de reiniciar la API.
        lastGovernedCursor.current = 0;
        lastNotificationCursor.current = 0;
        nextConnection.on('governedOperationsDelta', (incoming: unknown) => {
          if (disposed || connection !== nextConnection) return;
          const parsed = governedOperationsDeltaSchema.safeParse(incoming);
          if (!parsed.success) {
            console.warn('El aviso de cambios gobernados no cumple el contrato vigente.');
            scheduleGovernedRefresh();
            return;
          }
          const payload = parsed.data;
          if (payload.streamId !== lastGovernedStreamId.current) {
            lastGovernedCursor.current = 0;
            lastGovernedStreamId.current = payload.streamId;
          }
          if (payload.cursor <= lastGovernedCursor.current) return;
          const cursorGap = lastGovernedCursor.current > 0
            && payload.cursor !== lastGovernedCursor.current + 1;
          lastGovernedCursor.current = payload.cursor;
          governedTabSync.current?.publish(payload);
          if (cursorGap) {
            scheduleGovernedRefresh();
            return;
          }
          notify('governedOperationsDelta', payload);
          scheduleGovernedDelta(payload);
        });
        nextConnection.on('notificationsChanged', (payload: NotificationsChanged) => {
          if (disposed || connection !== nextConnection) return;
          if (payload.cursor <= lastNotificationCursor.current) return;
          lastNotificationCursor.current = payload.cursor;
          notify('notificationsChanged', payload);
          scheduleNotificationRefresh();
        });
        nextConnection.onreconnected(() => {
          if (disposed || connection !== nextConnection) return;
          lastGovernedCursor.current = 0;
          lastNotificationCursor.current = 0;
          setGovernedConnected(true);
          retryDelayMs = 2_000;
          scheduleGovernedRefresh();
          scheduleNotificationRefresh();
        });
        nextConnection.onreconnecting(() => {
          if (!disposed && connection === nextConnection) setGovernedConnected(false);
        });
        nextConnection.onclose((error) => {
          if (disposed || connection !== nextConnection) return;
          if (connection === nextConnection) connection = null;
          setGovernedConnected(false);
          reportRealtimeFailure('gobernado', 'el cierre', error);
          if (isAuthenticationFailure(error)) handleAuthenticationFailure(error, connectionToken);
          else scheduleReconnect();
        });
        await nextConnection.start();
        if (disposed) {
          await nextConnection.stop();
          return;
        }
        setGovernedConnected(true);
        leadership.current?.recordGovernedConnection();
        retryDelayMs = 2_000;
        const history = connectionHistory.current;
        if (history.governed || !history.initialFocus.focused
          || history.initialFocus.sequence !== getBrowserFocusSnapshot().sequence) {
          scheduleGovernedRefresh();
          scheduleNotificationRefresh();
        }
        history.governed = true;
      } catch (error) {
        if (disposed) return;
        connection = null;
        setGovernedConnected(false);
        reportRealtimeFailure('gobernado', 'el inicio', error);
        if (isAuthenticationFailure(error)) handleAuthenticationFailure(error, connectionToken);
        else scheduleReconnect();
      }
    }

    void connect();
    return () => {
      void stopConnection();
      if (refreshTimer.current) {
        clearTimeout(refreshTimer.current);
        refreshTimer.current = null;
      }
      if (deltaTimer.current) {
        clearTimeout(deltaTimer.current);
        deltaTimer.current = null;
      }
      pendingGovernedChanges.current.clear();
      pendingGovernedCursor.current = 0;
      if (notificationRefreshTimer.current) {
        clearTimeout(notificationRefreshTimer.current);
        notificationRefreshTimer.current = null;
      }
      if (governedStop.current === stopConnection) {
        governedStop.current = async () => undefined;
      }
    };
  }, [authenticatedUserId, sessionExpired, loginEventId, leadershipState, handleAuthenticationFailure, notify, scheduleGovernedDelta, scheduleGovernedRefresh, scheduleNotificationRefresh]);

  useEffect(() => {
    setOperationalConnected(false);
    if (!authenticatedUserId || sessionExpired || !['leader', 'unsupported'].includes(leadershipState) || !hasOperationalSubscribers) return;
    let disposed = false;
    let connection: ReturnType<HubConnectionBuilder['build']> | null = null;
    let connectionToken = getToken();
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let retryDelayMs = 2_000;

    const stopConnection = async () => {
      disposed = true;
      if (retryTimer) clearTimeout(retryTimer);
      retryTimer = null;
      const current = connection;
      connection = null;
      setOperationalConnected(false);
      if (current) await current.stop().catch(() => undefined);
    };
    operationalStop.current = stopConnection;

    const scheduleReconnect = () => {
      if (disposed || retryTimer) return;
      const delay = retryDelayMs;
      retryDelayMs = Math.min(retryDelayMs * 2, 30_000);
      retryTimer = setTimeout(() => {
        retryTimer = null;
        void connect();
      }, delay);
    };

    async function connect() {
      try {
        const baseUrl = await getApiBaseUrl();
        if (disposed) return;
        const nextConnection = new HubConnectionBuilder()
          .withUrl(`${baseUrl}/api/hubs/executionqueue`, {
            accessTokenFactory: () => { connectionToken = getToken(); return connectionToken ?? ''; },
          })
          .withAutomaticReconnect()
          .configureLogging(LogLevel.None)
          .build();
        connection = nextConnection;
        nextConnection.on('queueMetrics', (payload: QueueMetrics) => {
          if (!disposed && connection === nextConnection) notify('queueMetrics', payload);
        });
        nextConnection.on('queueJobs', (payload: unknown) => {
          if (!disposed && connection === nextConnection) notify('queueJobs', payload);
        });
        nextConnection.on('executionQueueJobsChanged', (payload: ExecutionQueueItemDto[]) => {
          if (!disposed && connection === nextConnection) notify('executionQueueJobsChanged', payload);
        });
        nextConnection.on('executionQueueProgressChanged', (payload: ExecutionQueueProgressUpdate) => {
          if (!disposed && connection === nextConnection) notify('executionQueueProgressChanged', payload);
        });
        nextConnection.on('executionQueueItemLogsChanged', (payload: ExecutionQueueItemLog[]) => {
          if (!disposed && connection === nextConnection) notify('executionQueueItemLogsChanged', payload);
        });
        nextConnection.onreconnecting(() => {
          if (!disposed && connection === nextConnection) {
            setOperationalConnected(false);
            notify('reconnecting');
          }
        });
        nextConnection.onreconnected(() => {
          if (disposed || connection !== nextConnection) return;
          retryDelayMs = 2_000;
          setOperationalConnected(true);
          notify('reconnected');
        });
        nextConnection.onclose((error) => {
          if (disposed || connection !== nextConnection) return;
          connection = null;
          setOperationalConnected(false);
          notify('closed');
          reportRealtimeFailure('operativo', 'el cierre', error);
          if (isAuthenticationFailure(error)) handleAuthenticationFailure(error, connectionToken);
          else scheduleReconnect();
        });
        await nextConnection.start();
        if (disposed) {
          await nextConnection.stop();
          return;
        }
        retryDelayMs = 2_000;
        setOperationalConnected(true);
        leadership.current?.recordOperationalConnection();
        const history = connectionHistory.current;
        if (history.operational || !history.initialFocus.focused
          || history.initialFocus.sequence !== getBrowserFocusSnapshot().sequence) notify('reconnected', undefined);
        history.operational = true;
        // La carga HTTP inicial ya reconcilia el snapshot canónico. Sólo una
        // reconexión real debe pedir una reconciliación adicional; notificarla
        // también durante el primer handshake duplicaba todas las consultas.
      } catch (error) {
        if (disposed) return;
        connection = null;
        setOperationalConnected(false);
        notify('closed');
        reportRealtimeFailure('operativo', 'el inicio', error);
        if (isAuthenticationFailure(error)) handleAuthenticationFailure(error, connectionToken);
        else scheduleReconnect();
      }
    }

    void connect();
    return () => {
      void stopConnection();
      if (operationalStop.current === stopConnection) {
        operationalStop.current = async () => undefined;
      }
    };
  }, [authenticatedUserId, sessionExpired, loginEventId, leadershipState, handleAuthenticationFailure, notify, hasOperationalSubscribers]);

  const value = useMemo(
    () => ({ subscribe, governedConnected, operationalConnected }),
    [governedConnected, operationalConnected, subscribe],
  );
  return (
    <ExecutionQueueRealtimeContext.Provider value={value}>
      {children}
    </ExecutionQueueRealtimeContext.Provider>
  );
}

export function useExecutionQueueRealtime() {
  return useContext(ExecutionQueueRealtimeContext).subscribe;
}

export function useGovernedOperationsRealtimeConnected() {
  return useContext(ExecutionQueueRealtimeContext).governedConnected;
}

export function useExecutionQueueRealtimeConnected() {
  return useContext(ExecutionQueueRealtimeContext).operationalConnected;
}
