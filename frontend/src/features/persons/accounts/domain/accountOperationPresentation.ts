import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { PersonAccountItem } from './personAccountRecipientTypes';

/**
 * Las filas de Cuenta presentan el trabajo pendiente relacionado, aunque la
 * operación se haya originado en un acceso o una conexión técnica. El historial
 * propio se conserva sólo como compatibilidad con contratos que todavía no
 * exponen pendingOperations.
 */
export function accountPendingOperations(
  account: Pick<PersonAccountItem, 'pendingOperations' | 'governedOperations'>,
): readonly GovernedOperationSummary[] {
  return account.pendingOperations ?? account.governedOperations ?? [];
}
