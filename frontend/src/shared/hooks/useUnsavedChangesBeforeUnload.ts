import { useCallback, useContext, useEffect, useRef } from 'react';
import { UnsavedChangesNavigationContext } from './UnsavedChangesNavigationContext';

/** Protección nativa del navegador usada por los formularios de definición. */
export function useUnsavedChangesBeforeUnload(hasUnsavedChanges: boolean, isSaving: boolean, blockSearchChanges = false, blockStateChanges = false, preventExitDuringSave = false, onDiscardConfirmed?: () => void) {
  const navigation = useContext(UnsavedChangesNavigationContext);
  const shouldBlockStateChange = navigation?.shouldBlockStateChange;
  const preventExitWhileSaving = preventExitDuringSave || navigation?.preventExitWhileSaving;
  const state = useRef({ dirty: hasUnsavedChanges, saving: isSaving, blockSearchChanges, blockStateChanges, shouldBlockStateChange, preventExitWhileSaving, onDiscardConfirmed });
  state.current = { dirty: hasUnsavedChanges, saving: isSaving, blockSearchChanges, blockStateChanges, shouldBlockStateChange, preventExitWhileSaving, onDiscardConfirmed };
  useEffect(() => navigation?.register(() => state.current), [navigation]);
  useEffect(() => {
    if (!(hasUnsavedChanges && !isSaving) && !(isSaving && preventExitWhileSaving)) return;
    const handleBeforeUnload = (event: BeforeUnloadEvent) => {
      if (!(state.current.dirty && !state.current.saving) && !(state.current.saving && state.current.preventExitWhileSaving)) return;
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', handleBeforeUnload);
    return () => window.removeEventListener('beforeunload', handleBeforeUnload);
  }, [hasUnsavedChanges, isSaving, preventExitWhileSaving]);
  return useCallback(() => { state.current.dirty = false; state.current.saving = false; }, []);
}
