import { useCallback, useContext, useEffect, useRef } from 'react';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { useUnsavedChangesBeforeUnload } from './useUnsavedChangesBeforeUnload';
import { UnsavedChangesNavigationContext } from './UnsavedChangesNavigationContext';

/** Control para formularios que no usan useEditableForm. */
export function useUnsavedChangesGuard(dirty: boolean, saving: boolean, options: { blockSearchChanges?: boolean; blockStateChanges?: boolean; registerBeforeClose?: boolean; preventExitWhileSaving?: boolean } = {}) {
  const layout = useContext(SplitLayoutContext);
  const navigation = useContext(UnsavedChangesNavigationContext);
  const current = useRef({ dirty, saving });
  current.current = { dirty, saving };
  const pending = useRef<Promise<boolean> | null>(null);
  const readDeparture = useCallback(() => ({ ...current.current, blockSearchChanges: false, blockStateChanges: false }), []);
  // El router controla el estado sólo cuando el formulario no registra su guard en el layout.
  const markClean = useUnsavedChangesBeforeUnload(
    dirty, saving, options.blockSearchChanges,
    options.blockStateChanges && (!layout || options.registerBeforeClose === false),
    options.preventExitWhileSaving ?? true,
  );

  const confirmDiscard = useCallback(async () => {
    if (current.current.saving) return false;
    if (!current.current.dirty) return true;
    if (pending.current) return false;
    pending.current = (navigation?.confirmDeparture
      ? navigation.confirmDeparture(new Set([readDeparture])) : confirmDiscardUnsavedChanges())
      .finally(() => { pending.current = null; });
    return pending.current;
  }, [navigation, readDeparture]);
  // La respuesta autoritativa ya terminó el guardado aunque React todavía no
  // haya renderizado isPending=false. El cierre previsto puede continuar.
  const markSaved = useCallback(() => { current.current = { dirty: false, saving: false }; markClean(); }, [markClean]);
  const discardThen = useCallback((action: () => void) => {
    if (current.current.saving) return false;
    if (!current.current.dirty) { action(); return true; }
    return confirmDiscard().then(confirmed => {
      if (confirmed) { markSaved(); action(); }
      return confirmed;
    });
  }, [confirmDiscard, markSaved]);
  useEffect(() => {
    if (options.registerBeforeClose === false) return;
    layout?.registerBeforeClose(confirmDiscard);
    return () => layout?.registerBeforeClose(null);
  }, [layout?.registerBeforeClose, confirmDiscard, options.registerBeforeClose]);
  return { confirmDiscard, markSaved, discardThen };
}
