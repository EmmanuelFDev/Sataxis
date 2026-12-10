import { governedModelTaskFeedback, type GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export interface GovernedUpdateReceipt {
  task?: GovernedModelTaskResult | null;
  saved: false;
  type: string;
  id: string;
  reconciliationTaskId: string;
}

export function isGovernedUpdateReceipt(value: unknown): value is GovernedUpdateReceipt {
  if (!value || typeof value !== 'object') return false;
  const receipt = value as Partial<GovernedUpdateReceipt>;
  return receipt.saved === false && typeof receipt.type === 'string'
    && typeof receipt.id === 'string' && typeof receipt.reconciliationTaskId === 'string'
    && receipt.reconciliationTaskId.length > 0;
}

export const GOVERNED_UPDATE_MESSAGE = 'Solicitud creada. Todos los cambios de la ficha quedan pendientes hasta que el Worker aplique la tarea gobernada.';

export function governedUpdateFeedback(receipt: GovernedUpdateReceipt): string {
  return receipt.task ? governedModelTaskFeedback(receipt.task) : GOVERNED_UPDATE_MESSAGE;
}
