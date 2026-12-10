import { useCallback, useEffect, useMemo, useRef, type ReactNode } from 'react';
import { useBlocker, type BlockerFunction } from 'react-router-dom';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { UnsavedChangesNavigationContext, type RetainedDraftNavigation, type UnsavedChangesNavigationState, type UnsavedChangesStateReader } from './UnsavedChangesNavigationContext';

export function UnsavedChangesNavigationProvider({ children }: { children: ReactNode }) {
  const guards = useRef(new Set<() => UnsavedChangesNavigationState>());
  const retainedDrafts = useRef(new Map<RetainedDraftNavigation, Set<() => UnsavedChangesNavigationState>>());
  const retainDraftsDuring = useCallback((matches: RetainedDraftNavigation) => {
    // Capturar sólo los contenedores existentes, nunca los formularios hijos
    // que se abren después. Sus propios borradores sí deben proteger Atrás.
    retainedDrafts.current.set(matches, new Set(guards.current));
    return () => { retainedDrafts.current.delete(matches); };
  }, []);
  const blockingGuards = useRef<UnsavedChangesNavigationState[]>([]);
  const confirmation = useRef<Promise<boolean> | null>(null);
  const confirmationOwner = useRef<'navigation' | 'departure' | null>(null);
  const navigationDuringDeparture = useRef(false);
  const register = useCallback((readState: () => UnsavedChangesNavigationState) => {
    guards.current.add(readState);
    return () => { guards.current.delete(readState); };
  }, []);
  const shouldBlock = useCallback<BlockerFunction>(({ currentLocation, nextLocation }) => {
    navigationDuringDeparture.current = confirmationOwner.current === 'departure';
    blockingGuards.current = [...guards.current].filter(read => ![...retainedDrafts.current].some(
      ([matches, retained]) => retained.has(read) && matches(currentLocation, nextLocation),
    )).map(read => read()).filter(state => {
      return ((state.dirty && !state.saving) || (state.saving && state.preventExitWhileSaving)) && (
        currentLocation.pathname !== nextLocation.pathname
        || (state.blockSearchChanges && currentLocation.search !== nextLocation.search)
        || (currentLocation.state !== nextLocation.state && (
          state.blockStateChanges
          || (state.saving && state.preventExitWhileSaving)
          || state.shouldBlockStateChange?.(currentLocation.state, nextLocation.state)
        ))
      );
    });
    return navigationDuringDeparture.current || blockingGuards.current.length > 0;
  }, []);
  const blocker = useBlocker(shouldBlock);
  const confirmDeparture = useCallback(async (scope?: ReadonlySet<UnsavedChangesStateReader>) => {
    if (confirmation.current) return false;
    const selectedStates = () => [...(scope ?? guards.current)].map(read => read());
    const states = selectedStates();
    if (states.some(state => state.saving)) return false;
    const dirtyStates = states.filter(state => state.dirty);
    if (!dirtyStates.length) return true;
    confirmationOwner.current = 'departure';
    confirmation.current = confirmDiscardUnsavedChanges().finally(() => {
      confirmation.current = null;
      confirmationOwner.current = null;
    });
    const confirmed = await confirmation.current;
    if (!confirmed || selectedStates().some(state => state.saving)) return false;
    dirtyStates.forEach(state => state.onDiscardConfirmed?.());
    return true;
  }, []);

  useEffect(() => {
    if (blocker.state !== 'blocked') return;
    if (navigationDuringDeparture.current || confirmationOwner.current === 'departure') {
      navigationDuringDeparture.current = false;
      blocker.reset();
      return;
    }
    if ([...guards.current].some(read => {
      const state = read();
      return state.saving && state.preventExitWhileSaving;
    })) {
      blocker.reset();
      return;
    }
    let active = true;
    const pendingGuards = blockingGuards.current;
    if (!confirmation.current) {
      confirmationOwner.current = 'navigation';
      confirmation.current = confirmDiscardUnsavedChanges().finally(() => {
        confirmation.current = null;
        confirmationOwner.current = null;
      });
    }
    void confirmation.current.then(confirmed => {
      if (!active) return;
      if (confirmed) {
        // Resolver el descarte antes de que la selección cierre el mismo formulario.
        // Sólo reciben la respuesta los borradores que bloquearon esta navegación.
        pendingGuards.forEach(state => state.onDiscardConfirmed?.());
        blocker.proceed();
      } else blocker.reset();
    });
    return () => { active = false; };
  }, [blocker]);

  const value = useMemo(() => ({ register, confirmDeparture, retainDraftsDuring }), [register, confirmDeparture, retainDraftsDuring]);
  return <UnsavedChangesNavigationContext.Provider value={value}>{children}</UnsavedChangesNavigationContext.Provider>;
}
