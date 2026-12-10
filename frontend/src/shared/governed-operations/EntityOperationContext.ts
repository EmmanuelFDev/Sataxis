import { createContext, useContext } from 'react';
import type { GovernedOperationSummary } from './governedOperationSchema';

export type EntityOperationTarget = { operation: GovernedOperationSummary } | { taskId: string; canManageFromContext?: boolean };

export type EntityOperationSelection = EntityOperationTarget & {
  beforeNavigate?: () => boolean | Promise<boolean>;
  /** Ancla visual efímera; nunca se guarda en el historial ni en la caché. */
  anchor?: HTMLElement;
};

export const EntityOperationContext = createContext<{
  open: (selection: EntityOperationSelection) => void;
  /** Cierra únicamente el menú contextual efímero que esté abierto. */
  closeMenu?: () => void;
  menuTaskId?: string | null;
  pendingTaskIds?: ReadonlySet<string>;
  setTaskPending?: (taskId: string, pending: boolean) => void;
} | null>(null);

export const useEntityOperationContext = () => useContext(EntityOperationContext);
