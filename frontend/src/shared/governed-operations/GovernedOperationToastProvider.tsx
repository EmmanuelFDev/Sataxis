import {
  createContext,
  createElement,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  type ReactNode,
} from 'react';
import { useNavigate } from 'react-router-dom';
import { accessChangeTasksTabNavigation, accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import {
  entityListNavigation,
  type EntityListNavigationKind,
} from '@/shared/navigation/entityListNavigation';
import {
  dismissNotification,
  notifyError,
  showOperationToast,
  type ToastAction,
} from '@/shared/hooks/useToastNotification';
import { isGovernedUpdateReceipt } from '@/shared/api/governedUpdate';
import {
  useExecutionQueueRealtime,
  useGovernedOperationsRealtimeConnected,
} from './ExecutionQueueRealtimeProvider';
import { loadGovernedEntityStates } from './loadGovernedEntityStates';
import {
  hasActiveGovernedOperationWork,
  type GovernedOperationSummary,
} from './governedOperationSchema';
import {
  ENTITY_OPERATION_TOAST_META,
  clearTrackedOperationToastTaskIds,
  markTrackedOperationToastTaskId,
  operationToastTitles,
  type TrackedEntityAction,
} from './governedOperationToastRegistry';
import { useAuth } from '@/features/auth/AuthContext';

export interface TrackGovernedOperationInput {
  kind: EntityListNavigationKind;
  action: TrackedEntityAction;
  entityId?: string | null;
  itemLabel?: string | null;
  itemIcon?: ReactNode | false;
  showItemIcon?: boolean;
  taskId?: string | null;
  initialStatus?: string | null;
  toastId?: string;
  loadingTitle?: string;
  successTitle?: string;
}

export interface ResolvedGovernedResultMetadata {
  entityId?: string | null;
  taskId?: string | null;
  initialStatus?: string | null;
  itemLabel?: string | null;
}

export interface RunTrackedOperationOptions<T> {
  kind: EntityListNavigationKind;
  action: TrackedEntityAction;
  entityId?: string | null;
  itemLabel?: string | ((result: T) => string | null | undefined);
  itemIcon?: ReactNode | false;
  showItemIcon?: boolean;
  loadingTitle?: string;
  successTitle?: string;
  errorTitle?: string;
  resolveResult?: (result: T) => ResolvedGovernedResultMetadata;
}

interface GovernedOperationToastContextValue {
  trackOperation: (input: TrackGovernedOperationInput) => string;
  runTrackedOperation: <T>(
    promise: Promise<T>,
    options: RunTrackedOperationOptions<T>,
  ) => Promise<T | false>;
}

interface ActiveTrackedEntry {
  toastId: string;
  kind: EntityListNavigationKind;
  action: TrackedEntityAction;
  entityId: string;
  taskId: string;
  itemLabel?: string;
  itemIcon?: ReactNode;
  loadingTitle: string;
  successTitle: string;
  startedAt: number;
  checking: boolean;
  recheckQueued: boolean;
  timers: ReturnType<typeof setTimeout>[];
}

const NON_WORKER_WAITING_STATUSES = new Set([
  'WaitingApproval',
  'PendingApproval',
  'WaitingManual',
  'Scheduled',
  'Blocked',
  'DispatchFailed',
]);

const MAX_TRACKING_DURATION_MS = 3 * 60_000;

export function extractGovernedResultMetadata(
  result: unknown,
  fallbackEntityId?: string | null,
): ResolvedGovernedResultMetadata {
  const safeFallbackId = fallbackEntityId && String(fallbackEntityId).trim() ? String(fallbackEntityId).trim() : null;
  if (!result || typeof result !== 'object') {
    return safeFallbackId ? { entityId: safeFallbackId } : {};
  }

  if (isGovernedUpdateReceipt(result)) {
    return {
      entityId: result.id || safeFallbackId,
      taskId: result.reconciliationTaskId,
      initialStatus: result.task?.applicationStatus ?? result.task?.workerDispatch?.status ?? result.task?.snapshot?.status ?? null,
    };
  }

  const record = result as Record<string, unknown>;
  if (record.executor === 'Api' && typeof record.applicationStatus === 'string') {
    return {
      entityId: safeFallbackId,
      taskId: record.applicationStatus !== 'Applied' && typeof record.id === 'string' ? record.id : null,
      initialStatus: record.applicationStatus,
    };
  }

  if (record.deleted === true || record.Deleted === true) {
    const rawId = record.id ?? record.Id;
    return {
      entityId: safeFallbackId ?? (typeof rawId === 'string' && rawId.trim() ? rawId : null),
      taskId: null,
      initialStatus: null,
    };
  }

  const rootDispatch = (record.workerDispatch ?? record.WorkerDispatch) as
    | { status?: string | null; Status?: string | null }
    | null
    | undefined;
  const rootSnapshot = (record.snapshot ?? record.Snapshot) as
    | { id?: string; Id?: string; status?: string | null; Status?: string | null }
    | null
    | undefined;

  if (rootDispatch || rootSnapshot) {
    const rawTaskId =
      record.taskId
      ?? record.TaskId
      ?? rootSnapshot?.id
      ?? rootSnapshot?.Id
      ?? record.id
      ?? record.Id;
    const rawStatus =
      rootDispatch?.status
      ?? rootDispatch?.Status
      ?? rootSnapshot?.status
      ?? rootSnapshot?.Status
      ?? record.status
      ?? record.Status;
    const rawEntityId = record.targetResourceId ?? record.resourceId;
    return {
      entityId: safeFallbackId ?? (typeof rawEntityId === 'string' && rawEntityId.trim() ? rawEntityId : null),
      taskId: typeof rawTaskId === 'string' && rawTaskId.trim() ? rawTaskId : null,
      initialStatus: typeof rawStatus === 'string' && rawStatus.trim() ? rawStatus : null,
    };
  }

  const rawEntityId = record.id ?? record.Id;
  const entityId = safeFallbackId ?? (typeof rawEntityId === 'string' && rawEntityId.trim() ? rawEntityId : null);

  const taskObj = (record.governedTask ?? record.task) as
    | {
        id?: string;
        taskId?: string;
        applicationStatus?: string | null;
        snapshot?: { id?: string; status?: string | null } | null;
        workerDispatch?: { status?: string | null } | null;
      }
    | null
    | undefined;
  if (taskObj?.applicationStatus === 'Applied') return { entityId, taskId: null, initialStatus: 'Applied' };

  const candidateOps = [
    ...(Array.isArray(record.governedOperations) ? record.governedOperations : []),
    ...(Array.isArray(record.pendingOperations) ? record.pendingOperations : []),
  ] as Array<{
    taskId?: string;
    applied?: boolean;
    isTerminal?: boolean;
    workerDispatch?: { status?: string | null } | null;
    presentationState?: string | null;
  }>;

  const activeOp = candidateOps.find((op) => !op.applied && !op.isTerminal) ?? candidateOps[0];

  const explicitTaskId =
    (typeof record.reconciliationTaskId === 'string' && record.reconciliationTaskId)
    || (typeof record.modelChangeTaskId === 'string' && record.modelChangeTaskId)
    || (typeof record.taskId === 'string' && record.taskId)
    || (typeof record.TaskId === 'string' && record.TaskId)
    || (typeof taskObj?.taskId === 'string' && taskObj.taskId)
    || (typeof taskObj?.id === 'string' && taskObj.id)
    || (typeof taskObj?.snapshot?.id === 'string' && taskObj.snapshot.id)
    || null;

  const matchedOp = explicitTaskId
    ? candidateOps.find((op) => op.taskId === explicitTaskId) ?? activeOp
    : activeOp;

  const taskId = explicitTaskId || (typeof matchedOp?.taskId === 'string' && matchedOp.taskId) || null;

  if (matchedOp?.applied) {
    return { entityId, taskId: null, initialStatus: null };
  }

  const initialStatus =
    (typeof record.modelChangeStatus === 'string' && record.modelChangeStatus)
    || taskObj?.applicationStatus
    || taskObj?.workerDispatch?.status
    || taskObj?.snapshot?.status
    || matchedOp?.workerDispatch?.status
    || matchedOp?.presentationState
    || null;

  return { entityId, taskId, initialStatus };
}

function resolveItemIcon(
  kind: EntityListNavigationKind,
  hasLabel: boolean,
  itemIcon?: ReactNode | false,
  showItemIcon = true,
): ReactNode | undefined {
  if (!hasLabel || showItemIcon === false || itemIcon === false) return undefined;
  if (itemIcon !== undefined) return itemIcon;
  const Icon = ENTITY_OPERATION_TOAST_META[kind].icon;
  return Icon ? createElement(Icon, { className: 'h-3.5 w-3.5', 'aria-hidden': true }) : undefined;
}

function fallbackRunTrackedOperation<T>(
  promise: Promise<T>,
  options: RunTrackedOperationOptions<T>,
): Promise<T | false> {
  const titles = operationToastTitles(options.kind, options.action);
  const toastId = `governed-op:${options.kind}:${Math.random().toString(36).slice(2, 9)}`;
  const initialLabel = typeof options.itemLabel === 'string' ? options.itemLabel : undefined;

  showOperationToast({
    id: toastId,
    tone: 'loading',
    title: options.loadingTitle ?? titles.loading,
    subtitle: initialLabel,
    itemIcon: resolveItemIcon(options.kind, Boolean(initialLabel), options.itemIcon, options.showItemIcon),
    duration: Infinity,
  });

  return promise.then(
    (result) => {
      const resolved = options.resolveResult?.(result) ?? extractGovernedResultMetadata(result, options.entityId);
      const label =
        resolved.itemLabel
        ?? (typeof options.itemLabel === 'function' ? options.itemLabel(result) : options.itemLabel)
        ?? undefined;
      const failed = resolved.initialStatus === 'Failed';
      showOperationToast({
        id: toastId,
        tone: failed ? 'error' : resolved.taskId ? 'info' : 'success',
        title: failed ? (options.errorTitle ?? titles.failed) : resolved.taskId ? titles.loading : (options.successTitle ?? titles.success),
        subtitle: label,
        itemIcon: resolveItemIcon(options.kind, Boolean(label), options.itemIcon, options.showItemIcon),
        duration: 5000,
      });
      return result;
    },
    (error: unknown) => {
      dismissNotification(toastId);
      if (error instanceof Error && error.name === 'AbortError') return false;
      notifyError(error, options.errorTitle ?? titles.failed);
      throw error;
    },
  );
}

const defaultContextValue: GovernedOperationToastContextValue = {
  trackOperation: (input) => {
    const toastId = input.toastId ?? `governed-op:${input.kind}:${Math.random().toString(36).slice(2, 9)}`;
    const titles = operationToastTitles(input.kind, input.action);
    const failed = input.initialStatus === 'Failed';
    showOperationToast({
      id: toastId,
      tone: failed ? 'error' : input.taskId ? 'info' : 'success',
      title: failed ? titles.failed : input.taskId ? (input.loadingTitle ?? titles.loading) : (input.successTitle ?? titles.success),
      subtitle: input.itemLabel || undefined,
      itemIcon: resolveItemIcon(input.kind, Boolean(input.itemLabel), input.itemIcon, input.showItemIcon),
      duration: 5000,
    });
    return toastId;
  },
  runTrackedOperation: fallbackRunTrackedOperation,
};

const GovernedOperationToastContext =
  createContext<GovernedOperationToastContextValue>(defaultContextValue);

export function GovernedOperationToastProvider({ children }: { children: ReactNode }) {
  const navigate = useNavigate();
  const subscribeRealtime = useExecutionQueueRealtime();
  const realtimeConnected = useGovernedOperationsRealtimeConnected();
  const { currentSysUser } = useAuth();
  const activeEntries = useRef(new Map<string, ActiveTrackedEntry>());
  const realtimeConnectedRef = useRef(realtimeConnected);
  realtimeConnectedRef.current = realtimeConnected;

  const clearEntry = useCallback((taskId: string) => {
    const entry = activeEntries.current.get(taskId);
    if (!entry) return;
    entry.timers.forEach((timer) => clearTimeout(timer));
    entry.timers = [];
    activeEntries.current.delete(taskId);
  }, []);

  useEffect(() => {
    return () => {
      for (const entry of activeEntries.current.values()) {
        entry.timers.forEach((timer) => clearTimeout(timer));
      }
      activeEntries.current.clear();
      clearTrackedOperationToastTaskIds();
    };
  }, [currentSysUser?.id]);

  const buildOpenEntityAction = useCallback(
    (
      kind: EntityListNavigationKind,
      entityId: string | null | undefined,
      toastId: string,
      action: TrackedEntityAction,
    ): ToastAction | undefined => {
      if (!entityId || action !== 'create' || kind === 'sodRule') return undefined;
      const meta = ENTITY_OPERATION_TOAST_META[kind];
      const nav = entityListNavigation({ kind, id: entityId });
      return {
        label: meta.viewLabel,
        onClick: () => {
          dismissNotification(toastId);
          navigate(nav.to, { state: nav.state });
        },
      };
    },
    [navigate],
  );

  const buildOpenGovernanceAction = useCallback(
    (toastId: string, label = 'Ver en Gobierno de cambios', taskId?: string): ToastAction => ({
      label,
      onClick: () => {
        dismissNotification(toastId);
        const target = taskId ? accessModelChangeTaskNavigation(taskId) : accessChangeTasksTabNavigation('model');
        navigate(target.to, { state: target.state });
      },
    }),
    [navigate],
  );

  const showNonWorkerStatusToast = useCallback(
    (
      toastId: string,
      kind: EntityListNavigationKind,
      action: TrackedEntityAction,
      status: string,
      itemLabel: string | undefined,
      itemIcon: ReactNode | undefined,
      entityId: string | null | undefined,
    ) => {
      const titles = operationToastTitles(kind, action);

      if (status === 'WaitingApproval' || status === 'PendingApproval') {
        showOperationToast({
          id: toastId,
          tone: 'info',
          title: titles.waitingApproval,
          subtitle: itemLabel,
          itemIcon,
          action: buildOpenGovernanceAction(toastId, 'Ver solicitud'),
          duration: 6500,
        });
        return;
      }

      if (status === 'WaitingManual') {
        showOperationToast({
          id: toastId,
          tone: 'info',
          title: titles.waitingManual,
          subtitle: itemLabel,
          itemIcon,
          action: buildOpenGovernanceAction(toastId, 'Ver en Gobierno de cambios'),
          duration: 6500,
        });
        return;
      }

      if (status === 'Scheduled') {
        showOperationToast({
          id: toastId,
          tone: 'info',
          title: titles.scheduled,
          subtitle: itemLabel,
          itemIcon,
          action: buildOpenEntityAction(kind, entityId, toastId, action) ?? buildOpenGovernanceAction(toastId),
          duration: 6500,
        });
        return;
      }

      showOperationToast({
        id: toastId,
        tone: 'warning',
        title: titles.blocked,
        subtitle: itemLabel,
        itemIcon,
        action: buildOpenGovernanceAction(toastId, 'Revisar en Gobierno de cambios'),
        duration: 7500,
      });
    },
    [buildOpenEntityAction, buildOpenGovernanceAction],
  );

  const finishWithSuccess = useCallback(
    (
      entry: ActiveTrackedEntry,
      operation?: GovernedOperationSummary,
    ) => {
      clearEntry(entry.taskId);
      const hasDerivedWork = Boolean(
        operation && (operation.childSummary.active > 0 || operation.childSummary.verificationPending > 0),
      );
      showOperationToast({
        id: entry.toastId,
        tone: 'success',
        title: entry.successTitle,
        subtitle: entry.itemLabel,
        secondarySubtitle: hasDerivedWork ? 'Aprovisionando accesos en segundo plano…' : undefined,
        itemIcon: entry.itemIcon,
        action: buildOpenEntityAction(entry.kind, entry.entityId, entry.toastId, entry.action),
        duration: entry.action === 'create' ? 3800 : 1600,
      });
    },
    [buildOpenEntityAction, clearEntry],
  );

  const finishWithFailure = useCallback(
    (
      entry: Pick<ActiveTrackedEntry, 'taskId' | 'toastId' | 'kind' | 'action' | 'itemLabel' | 'itemIcon'>,
      outcome: 'Failed' | 'Rejected' | 'Cancelled',
      detail?: string,
    ) => {
      clearEntry(entry.taskId);
      const titles = operationToastTitles(entry.kind, entry.action);
      const title = outcome === 'Rejected'
        ? titles.rejected
        : outcome === 'Cancelled'
          ? titles.cancelled
          : titles.failed;
      showOperationToast({
        id: entry.toastId,
        tone: outcome === 'Failed' ? 'error' : 'warning',
        title,
        subtitle: entry.itemLabel,
        secondarySubtitle: detail?.trim() || undefined,
        itemIcon: entry.itemIcon,
        action: buildOpenGovernanceAction(entry.toastId, 'Ver detalle en Gobierno', entry.taskId),
        duration: 8500,
      });
    },
    [buildOpenGovernanceAction, clearEntry],
  );

  const checkEntryState = useCallback(
    async (taskId: string) => {
      const entry = activeEntries.current.get(taskId);
      if (!entry) return;
      if (entry.checking) {
        entry.recheckQueued = true;
        return;
      }

      if (Date.now() - entry.startedAt > MAX_TRACKING_DURATION_MS) {
        clearEntry(taskId);
        showOperationToast({
          id: entry.toastId,
          tone: 'info',
          title: 'El Worker continúa procesando',
          subtitle: entry.itemLabel,
          itemIcon: entry.itemIcon,
          action: buildOpenGovernanceAction(entry.toastId),
          duration: 7000,
        });
        return;
      }

      entry.checking = true;
      entry.recheckQueued = false;
      try {
        const meta = ENTITY_OPERATION_TOAST_META[entry.kind];
        const states = await loadGovernedEntityStates(meta.resourceType, [entry.entityId]);
        if (!activeEntries.current.has(taskId)) return;

        const state = states.find((item) => String(item.entityId) === String(entry.entityId)) ?? states[0];
        const operations = [
          ...(state?.governedOperations ?? []),
          ...(state?.pendingOperations ?? []),
        ];
        const operation = operations.find((item) => item.taskId === entry.taskId);

        if (operation) {
          const dispatchStatus = operation.workerDispatch?.status ?? operation.presentationState;

          if (operation.applied || (operation.isTerminal && operation.status === 'Completed')) {
            finishWithSuccess(entry, operation);
            return;
          }

          if (operation.isTerminal) {
            if (operation.status === 'Rejected' || operation.presentationState === 'Rejected') {
              finishWithFailure(entry, 'Rejected', operation.errorMessage);
              return;
            }
            if (operation.status === 'Cancelled' || operation.presentationState === 'Cancelled') {
              finishWithFailure(entry, 'Cancelled', operation.errorMessage);
              return;
            }
            finishWithFailure(entry, 'Failed', operation.errorMessage);
            return;
          }

          if (dispatchStatus && NON_WORKER_WAITING_STATUSES.has(dispatchStatus)) {
            clearEntry(taskId);
            showNonWorkerStatusToast(
              entry.toastId,
              entry.kind,
              entry.action,
              dispatchStatus,
              entry.itemLabel,
              entry.itemIcon,
              entry.entityId,
            );
            return;
          }

          if (!hasActiveGovernedOperationWork(operation)) {
            finishWithSuccess(entry, operation);
            return;
          }
        } else if (state) {
          const anyActive = operations.some(hasActiveGovernedOperationWork);
          if (!anyActive) {
            if (entry.action === 'delete') {
              if (state.isDeleted) {
                finishWithSuccess(entry);
                return;
              }
            } else if (!state.isDeleted && !state.creationPending) {
              finishWithSuccess(entry);
              return;
            } else if (entry.action === 'create' && state.isDeleted) {
              finishWithFailure(entry, 'Failed');
              return;
            }
          }
        }

        // Si SignalR está caído, programar una nueva comprobación moderada.
        if (!realtimeConnectedRef.current && activeEntries.current.has(taskId)) {
          const retryTimer = setTimeout(() => {
            void checkEntryState(taskId);
          }, 3500);
          entry.timers.push(retryTimer);
        }
      } catch {
        // Error temporal de red: reintento suave una vez si sigue activa.
        if (activeEntries.current.has(taskId)) {
          const retryTimer = setTimeout(() => {
            void checkEntryState(taskId);
          }, 4000);
          entry.timers.push(retryTimer);
        }
      } finally {
        const current = activeEntries.current.get(taskId);
        if (current) {
          current.checking = false;
          if (current.recheckQueued) {
            current.recheckQueued = false;
            void checkEntryState(taskId);
          }
        }
      }
    },
    [
      buildOpenGovernanceAction,
      clearEntry,
      finishWithFailure,
      finishWithSuccess,
      showNonWorkerStatusToast,
    ],
  );

  useEffect(() => {
    return subscribeRealtime({
      governedOperationsDelta: (delta) => {
        if (activeEntries.current.size === 0) return;
        const matchedTaskIds = new Set<string>();
        for (const entry of activeEntries.current.values()) {
          const resourceType = ENTITY_OPERATION_TOAST_META[entry.kind].resourceType;
          const matches = delta.changes.some(
            (change) =>
              (change.operationId && change.operationId === entry.taskId)
              || (change.entityType === resourceType
                && (change.entityId === entry.entityId || change.changeKind === 'ListComposition')),
          );
          if (matches) matchedTaskIds.add(entry.taskId);
        }
        for (const taskId of matchedTaskIds) {
          void checkEntryState(taskId);
        }
      },
      reconnected: () => {
        for (const taskId of activeEntries.current.keys()) {
          void checkEntryState(taskId);
        }
      },
    });
  }, [checkEntryState, subscribeRealtime]);

  const trackOperation = useCallback(
    (input: TrackGovernedOperationInput): string => {
      const titles = operationToastTitles(input.kind, input.action);
      const toastId = input.toastId ?? `governed-op:${input.kind}:${input.taskId ?? Math.random().toString(36).slice(2, 9)}`;
      const itemLabel = input.itemLabel?.trim() || undefined;
      const itemIcon = resolveItemIcon(input.kind, Boolean(itemLabel), input.itemIcon, input.showItemIcon);
      const loadingTitle = input.loadingTitle ?? titles.loading;
      const successTitle = input.successTitle ?? titles.success;

      // 1. Aplicación síncrona inmediata (sin tarea gobernada)
      if (!input.taskId) {
        showOperationToast({
          id: toastId,
          tone: 'success',
          title: successTitle,
          subtitle: itemLabel,
          itemIcon,
          action: buildOpenEntityAction(input.kind, input.entityId, toastId, input.action),
          duration: input.action === 'create' ? 3800 : 1600,
        });
        return toastId;
      }

      markTrackedOperationToastTaskId(input.taskId);

      if (input.initialStatus === 'Failed') {
        finishWithFailure({ taskId: input.taskId, toastId, kind: input.kind, action: input.action, itemLabel, itemIcon }, 'Failed');
        return toastId;
      }

      // 2. Estado gobernado que no depende del Worker inmediato (aprobación, envío manual, programado, bloqueado)
      if (input.initialStatus && NON_WORKER_WAITING_STATUSES.has(input.initialStatus)) {
        showNonWorkerStatusToast(
          toastId,
          input.kind,
          input.action,
          input.initialStatus,
          itemLabel,
          itemIcon,
          input.entityId,
        );
        return toastId;
      }

      // 3. Sin entityId (caso excepcional): no se puede consultar estado por entidad; mostrar aviso calmo.
      if (!input.entityId) {
        showOperationToast({
          id: toastId,
          tone: 'info',
          title: loadingTitle,
          subtitle: itemLabel,
          itemIcon,
          action: buildOpenGovernanceAction(toastId),
          duration: 5500,
        });
        return toastId;
      }

      // 4. En ejecución en Worker: mantener spinner y esperar señal de SignalR (+ fallback liviano).
      clearEntry(input.taskId);
      showOperationToast({
        id: toastId,
        tone: 'loading',
        title: loadingTitle,
        subtitle: itemLabel,
        itemIcon,
        duration: Infinity,
      });

      const entry: ActiveTrackedEntry = {
        toastId,
        kind: input.kind,
        action: input.action,
        entityId: input.entityId,
        taskId: input.taskId,
        itemLabel,
        itemIcon,
        loadingTitle,
        successTitle,
        startedAt: Date.now(),
        checking: false,
        recheckQueued: false,
        timers: [],
      };
      activeEntries.current.set(input.taskId, entry);

      // Red de seguridad si el Worker resolvió antes de llegar el delta o SignalR no incluyó el entityId.
      for (const delayMs of [800, 2000, 4000, 7000]) {
        const timer = setTimeout(() => {
          void checkEntryState(input.taskId!);
        }, delayMs);
        entry.timers.push(timer);
      }

      return toastId;
    },
    [
      buildOpenEntityAction,
      buildOpenGovernanceAction,
      checkEntryState,
      clearEntry,
      finishWithFailure,
      showNonWorkerStatusToast,
    ],
  );

  const runTrackedOperation = useCallback(
    async <T,>(
      promise: Promise<T>,
      options: RunTrackedOperationOptions<T>,
    ): Promise<T | false> => {
      const titles = operationToastTitles(options.kind, options.action);
      const toastId = `governed-op:${options.kind}:${Math.random().toString(36).slice(2, 9)}`;
      const initialLabel = typeof options.itemLabel === 'string'
        ? options.itemLabel.trim() || undefined
        : undefined;

      showOperationToast({
        id: toastId,
        tone: 'loading',
        title: options.loadingTitle ?? titles.loading,
        subtitle: initialLabel,
        itemIcon: resolveItemIcon(options.kind, Boolean(initialLabel), options.itemIcon, options.showItemIcon),
        duration: Infinity,
      });

      try {
        const result = await promise;
        const resolved = options.resolveResult?.(result) ?? extractGovernedResultMetadata(result, options.entityId);
        const finalLabel = (
          resolved.itemLabel
          ?? (typeof options.itemLabel === 'function' ? options.itemLabel(result) : options.itemLabel)
          ?? initialLabel
        )?.trim() || undefined;

        trackOperation({
          kind: options.kind,
          action: options.action,
          entityId: resolved.entityId ?? options.entityId ?? null,
          taskId: resolved.taskId,
          initialStatus: resolved.initialStatus,
          itemLabel: finalLabel,
          itemIcon: options.itemIcon,
          showItemIcon: options.showItemIcon,
          toastId,
          loadingTitle: options.loadingTitle,
          successTitle: options.successTitle,
        });

        return result;
      } catch (error: unknown) {
        dismissNotification(toastId);
        if (error instanceof Error && error.name === 'AbortError') {
          return false;
        }
        notifyError(error, options.errorTitle ?? titles.failed);
        throw error;
      }
    },
    [trackOperation],
  );

  const value = useMemo<GovernedOperationToastContextValue>(
    () => ({ trackOperation, runTrackedOperation }),
    [runTrackedOperation, trackOperation],
  );

  return (
    <GovernedOperationToastContext.Provider value={value}>
      {children}
    </GovernedOperationToastContext.Provider>
  );
}

export function useGovernedOperationToast() {
  return useContext(GovernedOperationToastContext);
}
