import { describe, expect, it } from 'vitest';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { AccessDeviation } from '../domain/accessDeviationTypes';
import { canResolveRecipientAccount } from './useAccessDeviationResolutionForm';

const base = {
  id: 'desvio',
  key: 'desvio',
  deviationNumber: 'DESVIO-1',
  deviationType: 'MissingRecipientAccount',
  status: 'Open',
  connectorId: 'conector',
  isDeleted: false,
} as AccessDeviation;

function pending(entityType: string, jobType: string): GovernedOperationSummary {
  return {
    entityType,
    jobType,
    isPending: true,
    childSummary: { active: 0, verificationPending: 0 },
    presentationState: 'PendingApproval',
  } as GovernedOperationSummary;
}

describe('canResolveRecipientAccount', () => {
  it('bloquea otra selección mientras la propuesta de Cuenta receptora está pendiente', () => {
    expect(canResolveRecipientAccount({
      ...base,
      pendingOperations: [pending('Account', 'AccessModelReconciliation')],
    })).toBe(false);
  });

  it('no confunde otra actividad relacionada con una selección de Cuenta receptora', () => {
    expect(canResolveRecipientAccount({
      ...base,
      pendingOperations: [pending('AccessRemediationTask', 'AccessRemediationExecution')],
    })).toBe(true);
  });
});
