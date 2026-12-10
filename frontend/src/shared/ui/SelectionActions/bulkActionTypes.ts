import type { ReactNode } from 'react';
import type { SelectionActionVariant } from './SelectionActions.types';

export interface BulkActionDefinition<T, TId extends string | number = string | number> {
  id: string;
  label: string | ((selectedItems: T[]) => string);
  icon?: ReactNode;
  variant?: SelectionActionVariant;
  /** Predicado de negocio: evalúa si este ítem individual admite la acción masiva */
  isEligible: (item: T) => boolean;
  /** Motivo de inhabilitación opcional para trazabilidad o diagnóstico */
  getIneligibleReason?: (item: T) => string | undefined;
  /** Configuración de confirmación opcional */
  requiresConfirmation?: boolean;
  confirmationMode?: 'inline' | 'dialog';
  confirmationTitle?: string;
  confirmationMessage?: ReactNode | ((selectedItems: T[]) => ReactNode);
  confirmLabel?: ReactNode;
  /** Callback al confirmar o ejecutar la acción */
  onExecute: (selectedItems: T[], selectedIds: TId[]) => void | Promise<void>;
}
