import { useCallback, useContext, useEffect, useRef } from 'react';
import { confirmDiscardUnsavedChanges } from '@/shared/forms/confirmDiscardUnsavedChanges';
import { useUnsavedChangesBeforeUnload } from '@/shared/hooks/useUnsavedChangesBeforeUnload';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { setModalInProgress$ } from '@/shared/ui/Modal/modalSignals';

export interface UseOrganizationUnitUnsavedChangesGuardParams {
  hasUnsavedChanges: boolean;
  isSaving: boolean;
  onDiscard: () => void;
  onClose?: () => void;
}

export interface UseOrganizationUnitUnsavedChangesGuardReturn {
  handleCancel: () => Promise<boolean>;
  authorizeSuccessfulSaveClose: () => void;
}

export function useOrganizationUnitUnsavedChangesGuard({
  hasUnsavedChanges,
  isSaving,
  onDiscard,
  onClose,
}: UseOrganizationUnitUnsavedChangesGuardParams): UseOrganizationUnitUnsavedChangesGuardReturn {
  const allowCloseAfterSuccessfulSaveRef = useRef(false);
  const current = useRef({ hasUnsavedChanges, isSaving, onDiscard, onClose });
  current.current = { hasUnsavedChanges, isSaving, onDiscard, onClose };
  const pending = useRef<Promise<boolean> | null>(null);

  const authorizeSuccessfulSaveClose = useCallback(() => {
    allowCloseAfterSuccessfulSaveRef.current = true;
  }, []);

  const handleCancel = useCallback(async (): Promise<boolean> => {
    const { hasUnsavedChanges, isSaving, onDiscard, onClose } = current.current;
    // Si acaba de completarse un guardado exitoso, consumimos la autorización y permitimos el cierre
    if (allowCloseAfterSuccessfulSaveRef.current) {
      allowCloseAfterSuccessfulSaveRef.current = false;
      onClose?.();
      return true;
    }

    // Una escritura pendiente no autoriza a descartar el borrador ni sus relaciones.
    if (isSaving) return false;
    if (!hasUnsavedChanges) {
      onDiscard();
      onClose?.();
      return true;
    }

    pending.current ??= confirmDiscardUnsavedChanges().finally(() => { pending.current = null; });
    const confirmed = await pending.current;

    if (confirmed) {
      onDiscard();
      onClose?.();
      return true;
    }

    return false;
  }, []);

  // Registro en SplitLayoutContext para el botón 'X'
  const ctx = useContext(SplitLayoutContext);
  useEffect(() => {
    ctx?.registerBeforeClose(handleCancel);
    return () => ctx?.registerBeforeClose(null);
  }, [ctx?.registerBeforeClose, handleCancel]);

  // Sincronización con señal reactiva para modales
  useEffect(() => {
    setModalInProgress$.setSubject = hasUnsavedChanges && !isSaving;
    return () => {
      setModalInProgress$.setSubject = false;
    };
  }, [hasUnsavedChanges, isSaving]);

  // Protección ante recarga de página / cierre de pestaña
  useUnsavedChangesBeforeUnload(hasUnsavedChanges, isSaving);

  return {
    handleCancel,
    authorizeSuccessfulSaveClose,
  };
}
