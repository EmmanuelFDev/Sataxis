import { operationTaskNavigation } from './operationTaskNavigation';
import { lazy, Suspense, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { EntityOperationContext, type EntityOperationSelection, type EntityOperationTarget } from './EntityOperationContext';
import { entityOperationStep, retainsEntityOperationParent, type EntityOperationView } from './entityOperationNavigation';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';

const OperationDialog = lazy(() => import('@/features/entity-operations/components/EntityOperationDialog')
  .then(module => ({ default: module.EntityOperationDialog })));
const AccessOperationDialog = lazy(() => import('@/features/entity-operations/components/AccessRemediationEntityOperationDialog')
  .then(module => ({ default: module.AccessRemediationEntityOperationDialog })));

export function EntityOperationContextProvider({ children }: { children: ReactNode }) {
  const location = useLocation();
  const navigate = useNavigate();
  const navigationGuard = useContext(UnsavedChangesNavigationContext);
  const [stored, setStored] = useHistoryEntryViewState<{
    entryKey: string; selectionId: string; target: EntityOperationTarget;
  } | null>('entity-operation', null);
  const [pendingTaskIds, setPendingTaskIds] = useState<ReadonlySet<string>>(() => new Set());
  const guard = useRef<{ selectionId: string; beforeNavigate: EntityOperationSelection['beforeNavigate']; anchor?: HTMLElement } | null>(null);
  const dismissed = useRef(new Set<string>());
  // La apertura del menú es efímera, como en TableButtonDropdown. Sólo las
  // vistas de contenido pueden restaurarse mediante Atrás/Adelante.
  const menu = useRef<{ entryKey: string; selectionId: string } | null>(null);
  if (menu.current && menu.current.entryKey !== location.key) menu.current = null;
  // Un estado de otra ficha puede conservar metadatos del router. Sólo abrir
  // en entradas creadas por este recorrido, nunca por copiar ese estado.
  const steps = useRef(new Map<string, string | null>());
  const retention = useRef<{ selectionId: string; release?: () => void } | null>(null);
  const step = entityOperationStep(location);
  if (step && steps.current.has(step.entryId) && steps.current.get(step.entryId) === null) {
    steps.current.set(step.entryId, location.key);
  }
  const ownsView = stored && step && step.view !== 'actions'
    && stored.selectionId === step.selectionId && steps.current.get(step.entryId) === location.key;
  const belongs = stored && (stored.entryKey === location.key || ownsView);
  const selection = belongs && !dismissed.current.has(stored.selectionId)
    && (ownsView || menu.current?.selectionId === stored.selectionId) ? stored : null;
  const accessOperation = selection && 'operation' in selection.target
    && selection.target.operation.taskKind === 'AccessRemediationTask' ? selection.target.operation : null;
  const retain = useCallback((selectionId: string) => {
    if (retention.current?.selectionId === selectionId) return;
    retention.current?.release?.();
    retention.current = { selectionId, release: navigationGuard?.retainDraftsDuring?.(retainsEntityOperationParent(location, selectionId)) };
  }, [location, navigationGuard]);
  useLayoutEffect(() => {
    if (selection) retain(selection.selectionId);
  }, [selection, retain]);
  useLayoutEffect(() => () => retention.current?.release?.(), []);
  const open = useCallback((next: EntityOperationSelection) => {
    const selectionId = crypto.randomUUID();
    menu.current = { entryKey: location.key, selectionId };
    retain(selectionId);
    guard.current = { selectionId, beforeNavigate: next.beforeNavigate, anchor: next.anchor };
    const target: EntityOperationTarget = 'operation' in next ? { operation: next.operation }
      : { taskId: next.taskId, canManageFromContext: next.canManageFromContext };
    setStored({ entryKey: location.key, selectionId, target });
  }, [location.key, retain, setStored]);
  const view = step?.selectionId === selection?.selectionId ? step?.view ?? 'actions' : 'actions';
  const menuTaskId = selection && view === 'actions'
    ? 'taskId' in selection.target ? selection.target.taskId : selection.target.operation.taskId : null;
  const setTaskPending = useCallback((taskId: string, pending: boolean) => {
    setPendingTaskIds(current => {
      if (current.has(taskId) === pending) return current;
      const next = new Set(current);
      if (pending) next.add(taskId); else next.delete(taskId);
      return next;
    });
  }, []);
  const closeMenu = useCallback(() => {
    const current = menu.current;
    if (!current) return;
    menu.current = null;
    dismissed.current.add(current.selectionId);
    if (stored?.selectionId === current.selectionId) setStored(null);
  }, [setStored, stored?.selectionId]);
  const context = useMemo(
    () => ({ open, closeMenu, menuTaskId, pendingTaskIds, setTaskPending }),
    [open, closeMenu, menuTaskId, pendingTaskIds, setTaskPending],
  );
  const changeView = (view: EntityOperationView, replace = false) => {
    if (!selection || view === 'actions') return;
    menu.current = null;
    const entryId = crypto.randomUUID();
    steps.current.set(entryId, null);
    navigate({ pathname: location.pathname, search: location.search, hash: location.hash }, { replace,
      state: { ...location.state, entityOperation: { entryId, selectionId: selection.selectionId, originEntryKey: selection.entryKey, view } } });
  };
  const close = () => {
    if (!selection) return;
    if (menu.current?.selectionId === selection.selectionId) menu.current = null;
    dismissed.current.add(selection.selectionId); setStored(null);
  };
  const openTask = () => {
    if (!selection) return;
    const taskId = 'taskId' in selection.target ? selection.target.taskId : selection.target.operation.taskId;
    const navigation = 'operation' in selection.target ? operationTaskNavigation(selection.target.operation) : accessModelChangeTaskNavigation(taskId);
    // El contenedor conserva la autoridad de navegación aunque retire el menú.
    if (view === 'actions') close();
    navigate(navigation.to, { state: navigation.state, replace: navigation.replace });
  };
  return <EntityOperationContext.Provider value={context}>
    {children}
    {selection && <Suspense fallback={null}>
      {accessOperation ? <AccessOperationDialog key={selection.selectionId} taskId={accessOperation.taskId}
        readOnly={accessOperation.canManageFromContext === false}
        view={view} onViewChange={changeView} onBack={() => navigate(-1)} onOpenTask={openTask}
        beforeNavigate={guard.current?.selectionId === selection.selectionId ? guard.current.beforeNavigate : undefined}
        anchor={guard.current?.selectionId === selection.selectionId ? guard.current.anchor : undefined}
        onClose={close} /> : <OperationDialog key={selection.selectionId} target={selection.target}
        view={view}
        onViewChange={changeView} onBack={() => navigate(-1)}
        onOpenTask={openTask}
        beforeNavigate={guard.current?.selectionId === selection.selectionId ? guard.current.beforeNavigate : undefined}
        anchor={guard.current?.selectionId === selection.selectionId ? guard.current.anchor : undefined}
        onClose={close} />}
    </Suspense>}
  </EntityOperationContext.Provider>;
}
