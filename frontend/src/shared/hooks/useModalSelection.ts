import { useEffect, useRef } from 'react';
import type { EntityId } from '@/shared/entityId';

export interface UseModalSelectionOptions {
  id: EntityId | null;
  mode: 'view' | 'edit' | 'create' | null;
  /** Espera a que la fuente capaz de resolver el ID esté hidratada. */
  ready?: boolean;
  closeWhenUnselected?: boolean;
  manager: {
    isOpen?: boolean;
    openViewById: (id: EntityId) => Promise<boolean>;
    openEditById: (id: EntityId) => Promise<boolean>;
    openModal?: () => Promise<boolean>;
    closeModal?: () => Promise<unknown>;
  };
  onRejected?: (attempt: {
    id: EntityId | null;
    mode: 'view' | 'edit' | 'create' | null;
    action: 'open' | 'close';
  }) => void;
}

/**
 * Hook puro y de responsabilidad única para aplicar la selección de un ID en un modal/drawer.
 * No interactúa con React Router, consultas HTTP, paginación ni entidades completas.
 */
export function useModalSelection({
  id,
  mode,
  ready = true,
  closeWhenUnselected = false,
  manager,
  onRejected,
}: UseModalSelectionOptions): void {
  const processedSignatureRef = useRef<string | null>(null);
  const managesCurrentSelectionRef = useRef(false);
  const callbacksRef = useRef({ id, mode, manager, onRejected });
  callbacksRef.current = { id, mode, manager, onRejected };

  // Cambiar callbacks o refrescar la ficha no cancela una decisión en curso.
  useEffect(() => {
    if (!ready) return;
    if (callbacksRef.current.id !== id || callbacksRef.current.mode !== mode) return;
    const currentManager = callbacksRef.current.manager;
    let isMounted = true;

    if (!mode || (mode !== 'create' && !id)) {
      processedSignatureRef.current = null;
      if (
        closeWhenUnselected &&
        managesCurrentSelectionRef.current &&
        currentManager.isOpen !== false &&
        currentManager.closeModal
      ) {
        managesCurrentSelectionRef.current = false;
        void Promise.resolve(currentManager.closeModal()).then((closed) => {
          if (isMounted && closed === false) {
            callbacksRef.current.onRejected?.({ id: null, mode: null, action: 'close' });
          }
        }).catch(() => {
          if (isMounted) callbacksRef.current.onRejected?.({ id: null, mode: null, action: 'close' });
        });
      }
      managesCurrentSelectionRef.current = false;
      return () => { isMounted = false; };
    }

    const currentSignature = mode === 'create' ? 'create' : `${mode}:${id}`;
    if (processedSignatureRef.current === currentSignature) {
      return;
    }

    // Registrar la firma inmediatamente para evitar ejecuciones concurrentes en re-renders síncronos
    processedSignatureRef.current = currentSignature;
    managesCurrentSelectionRef.current = true;

    const execute = async () => {
      try {
        const success = mode === 'create'
          ? await currentManager.openModal?.() ?? false
          : mode === 'edit'
            ? await currentManager.openEditById(id as EntityId)
            : await currentManager.openViewById(id as EntityId);

        if (isMounted && !success) {
          // Si el manager rechazó la apertura, revertir la firma para permitir reintentos
          if (processedSignatureRef.current === currentSignature) {
            processedSignatureRef.current = null;
          }
          managesCurrentSelectionRef.current = false;
          callbacksRef.current.onRejected?.({ id, mode, action: 'open' });
        }
      } catch {
        if (isMounted && processedSignatureRef.current === currentSignature) {
          processedSignatureRef.current = null;
          managesCurrentSelectionRef.current = false;
        }
        if (isMounted) callbacksRef.current.onRejected?.({ id, mode, action: 'open' });
      }
    };

    void execute();

    return () => {
      isMounted = false;
    };
  }, [closeWhenUnselected, id, mode, ready]);
}

export default useModalSelection;
