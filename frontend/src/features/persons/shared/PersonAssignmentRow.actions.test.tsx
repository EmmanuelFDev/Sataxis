// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { PersonAssignmentRow } from './PersonAssignmentRow';

afterEach(cleanup);

const failedOperation = governedOperationSummarySchema.parse({
  taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'Account',
  operationType: 'VerifyExternalIdentity',
  operationLabel: 'Verificar identidad externa',
  actionLabel: null,
  jobType: 'AccountExternalIdentityVerification',
  status: 'Failed',
  presentationState: 'RequiresAttention',
  summary: 'La verificación requiere atención.',
  requestedAt: '2026-12-10T12:00:00Z',
  availableAt: '2026-12-10T12:00:00Z',
  isPending: false,
  isTerminal: true,
  applied: true,
  effectiveState: 'Failed',
  childSummary: { total: 1, active: 0, failed: 1, completed: 0, cancelled: 0 },
});

it('conserva las acciones de la fila cuando una operación gobernada requiere atención', () => {
  render(<MemoryRouter><PersonAssignmentRow
    id="account-1"
    title="sarasa"
    governedOperations={[failedOperation]}
    action={<button type="button" aria-label="Acciones de la Cuenta">...</button>}
  /></MemoryRouter>);

  expect(screen.getByRole('link', { name: /Aplicado con errores derivados/ })).toBeTruthy();
  expect(screen.getByRole('button', { name: 'Acciones de la Cuenta' })).toBeTruthy();
});
