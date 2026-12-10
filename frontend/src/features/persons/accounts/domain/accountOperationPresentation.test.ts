import { describe, expect, it } from 'vitest';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { accountPendingOperations } from './accountOperationPresentation';

function operation(taskId: string, presentationState: string): GovernedOperationSummary {
  return { taskId, presentationState } as GovernedOperationSummary;
}

describe('accountPendingOperations', () => {
  it('mantiene visible el fallo relacionado aunque una edición posterior haya terminado', () => {
    const completedUpdate = operation('00000000-0000-0000-0000-000000000001', 'Completed');
    const unresolvedAccess = operation('00000000-0000-0000-0000-000000000002', 'RequiresAttention');

    expect(accountPendingOperations({
      governedOperations: [completedUpdate],
      pendingOperations: [unresolvedAccess],
    })).toEqual([unresolvedAccess]);
  });

  it('no presenta una operación histórica cuando el backend confirma que no hay pendientes', () => {
    const completedUpdate = operation('00000000-0000-0000-0000-000000000001', 'Completed');

    expect(accountPendingOperations({
      governedOperations: [completedUpdate],
      pendingOperations: [],
    })).toEqual([]);
  });

  it('conserva compatibilidad cuando el contrato anterior no incluye pendingOperations', () => {
    const ownOperation = operation('00000000-0000-0000-0000-000000000001', 'RequiresAttention');

    expect(accountPendingOperations({ governedOperations: [ownOperation] })).toEqual([ownOperation]);
  });
});
