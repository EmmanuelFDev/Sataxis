import { useCallback, useContext, useMemo, useRef } from 'react';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { UnsavedChangesNavigationContext, type UnsavedChangesStateReader } from './UnsavedChangesNavigationContext';

/** Delimita los borradores de un drawer sin retirar su protección de navegación. */
export function useUnsavedChangesScope() {
  const parent = useContext(UnsavedChangesNavigationContext);
  const readers = useRef(new Set<UnsavedChangesStateReader>());
  const standaloneConfirmation = useRef<Promise<boolean> | null>(null);
  const register = useCallback((read: UnsavedChangesStateReader) => {
    readers.current.add(read);
    const unregister = parent?.register(read);
    return () => { readers.current.delete(read); unregister?.(); };
  }, [parent]);
  const confirmDeparture = useCallback(async (scope?: ReadonlySet<UnsavedChangesStateReader>) => {
    const selected = scope ?? readers.current;
    // El proveedor raíz conserva una sola confirmación y coordina Atrás/Adelante
    // mientras se confirma una acción local del drawer.
    if (parent?.confirmDeparture) return parent.confirmDeparture(selected);
    if (standaloneConfirmation.current) return false;
    const states = [...selected].map(read => read());
    if (states.some(state => state.saving)) return false;
    const dirty = states.filter(state => state.dirty);
    if (!dirty.length) return true;
    standaloneConfirmation.current = confirmDiscardUnsavedChanges().finally(() => { standaloneConfirmation.current = null; });
    const confirmed = await standaloneConfirmation.current;
    if (!confirmed || [...selected].some(read => read().saving)) return false;
    dirty.forEach(state => state.onDiscardConfirmed?.());
    return true;
  }, [parent]);
  const navigation = useMemo(() => ({ ...parent, register, confirmDeparture }), [parent, register, confirmDeparture]);
  return { navigation, confirmDeparture };
}
