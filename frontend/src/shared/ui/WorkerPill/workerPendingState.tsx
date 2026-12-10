import type { ReactNode } from 'react';
import { WorkerPill } from './WorkerPill';

export interface WorkerPendingStateOptions {
  label?: string;
  message?: string;
}

/**
 * Estado de presentación agnóstico para controles bloqueados por el Worker.
 * No conoce entidades ni componentes concretos: puede aplicarse con spread a
 * cualquier modelo de fila que admita estos campos de interacción/presentación.
 */
export interface WorkerPendingState {
  disabled: true;
  disabledReason: string;
  statusIndicator: ReactNode;
  compactStatusIndicator: ReactNode;
}

export function createWorkerPendingState({
  label = 'Pendiente en Worker',
  message = 'El elemento continúa bloqueado hasta que el Worker procese la operación pendiente.',
}: WorkerPendingStateOptions = {}): WorkerPendingState {
  return {
    disabled: true,
    disabledReason: label,
    statusIndicator: <WorkerPill title={message}>{label}</WorkerPill>,
    compactStatusIndicator: (
      <WorkerPill compact title={message}>{label}</WorkerPill>
    ),
  };
}
