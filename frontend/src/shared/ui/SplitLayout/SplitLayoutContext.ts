import React, { createContext, useContext, type ReactNode } from 'react';
import type { SplitModalHeight } from './types';
import type { EntityId } from '@/shared/entityId';

export type SplitLayoutMode = 'split' | 'fullscreen' | 'drawer' | 'modal' | 'split-full' | 'panel' | 'table-panel';

export interface SplitLayoutContextType {
  panelOpen: boolean;
  setPanelOpen: React.Dispatch<React.SetStateAction<boolean>>;
  isMaximized: boolean;
  setIsMaximized: React.Dispatch<React.SetStateAction<boolean>>;
  isNavigatedView: boolean;
  setIsNavigatedView: React.Dispatch<React.SetStateAction<boolean>>;
  isExpanded: boolean;
  isListExpanded?: boolean;
  setIsListExpanded?: React.Dispatch<React.SetStateAction<boolean>>;
  layoutMode?: SplitLayoutMode;
  modalHeight?: SplitModalHeight;
  onCloseDetail?: () => void;
  /** Solo el setter — no exponemos el valor para evitar re-renders en los consumidores */
  setDetailActions: (actions: ReactNode) => void;
  /** Etiqueta del detalle leído; no sustituye los datos ni versiones del formulario. */
  setDetailTitle?: (value: { id: EntityId; title: string } | null) => void;
  /** Indica si el detalle activo tiene pestañas por diseño */
  hasTabs?: boolean;
  /** Apertura del formulario, independiente de expansión, edición y navegación. */
  detailOpen?: boolean;
  /**
   * Registra una función que se evalúa antes de cerrar el panel.
   * Si retorna `false`, el cierre se cancela (ej: el usuario tenía cambios sin guardar).
   * Pasa `null` para desregistrar (en el cleanup del useEffect/useLayoutEffect del hook).
   */
  registerBeforeClose: (fn: (() => Promise<boolean>) | null) => void;
  registerBeforeEdit?: (fn: () => Promise<boolean>) => () => void;
}

export const SplitLayoutContext = createContext<SplitLayoutContextType | null>(null);

export function useSplitLayout() {
  const ctx = useContext(SplitLayoutContext);
  if (!ctx) {
    throw new Error('useSplitLayout must be used within a SplitLayout');
  }
  return ctx;
}
