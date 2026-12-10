// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { AgileEntityReference } from '@/features/agile-governance/shared/domain/agileCommon.types';
import { useFormalLogicalAccountStepView } from '../../organization/components/FormalLogicalAccountReview';
import { useFormalLogicalAccountReview } from '../../organization/hooks/useFormalLogicalAccountReview';
import { PersonAgileAssignmentModal } from './PersonAgileAssignmentModal';
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: () => true,
}));

vi.mock('@/shared/hooks/usePersonFunctionPolicy', () => ({
  usePersonFunctionPolicy: () => ({ data: { allowMultipleSimultaneousPersonFunctions: true } }),
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Optional' }),
}));
vi.mock('@/features/agile-governance/shared/components/AgileStructurePicker', () => ({
  AgileStructurePicker: ({ onChange }: { onChange: (value: AgileEntityReference) => void }) =>
    <button type="button" onClick={() => onChange({ id: 'squad', code: 'S', name: 'Norte' })}>Elegir Squad</button>,
}));
vi.mock('@/features/agile-governance/shared/components/AgileRolePicker', () => ({
  AgileRolePicker: ({ onChange }: { onChange: (value: AgileEntityReference) => void }) =>
    <button type="button" onClick={() => onChange({ id: 'role', code: 'R', name: 'Analista' })}>Elegir Rol</button>,
}));
vi.mock('./AgileAssignmentValidityWarning', () => ({ AgileAssignmentValidityWarning: () => null }));

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it('conserva el Rol, la estructura y el borrador de Cuenta dentro del mismo modal al volver o fallar el guardado', async () => {
  const user = userEvent.setup();
  const onSubmit = vi.fn().mockResolvedValueOnce(false).mockResolvedValueOnce(true);
  const onClose = vi.fn();
  const rows: LogicalAccountRequirementPreview[] = [{
    applicationId: 'app', applicationName: 'Créditos', connectorId: 'connector', connectorName: 'Directorio',
    effectiveAt: '2030-01-01T00:00:00Z', isReturn: false, status: 'MissingAccount', proposedName: 'cuenta',
    nameIssue: null, previewVersion: 'version-cuenta',
  }];

  function Scenario() {
    const review = useFormalLogicalAccountReview();
    const accountStepView = useFormalLogicalAccountStepView({
      rows: review.rows,
      previous: review.previous,
      complete: review.complete,
      step1Label: 'Asignación Agile',
    });
    return <>
      <PersonAgileAssignmentModal open persisted onClose={onClose} onSubmit={onSubmit}
        accountStepView={accountStepView}
        onReviewAccounts={() => review.review(rows)} />
      <SataxisDialogHost />
    </>;
  }

  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <Scenario />
  </QueryClientProvider>);
  const form = () => within(screen.getByRole('dialog', { name: 'Asignar estructura Ágil' }));
  fireEvent.click(form().getByRole('button', { name: 'Elegir Squad' }));
  fireEvent.click(form().getByRole('button', { name: 'Elegir Rol' }));
  fireEvent.click(form().getByRole('button', { name: 'Asignar' }));

  const review = within(await screen.findByRole('dialog', { name: 'Cuentas para los accesos' }));
  // Reemplaza la vista en el mismo modal: no queda otro diálogo de Paso 1 visible simultáneamente
  expect(screen.queryByRole('dialog', { name: 'Asignar estructura Ágil' })).toBeNull();
  const choice = within(review.getByRole('radiogroup', { name: 'Resolución de Créditos / Directorio' }));
  await user.click(choice.getByRole('radio', { name: /Resolver después/ }));
  await user.click(review.getByRole('button', { name: 'Volver' }));
  const discard = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
  fireEvent.click(discard.getByRole('button', { name: 'Seguir editando' }));
  expect(choice.getByRole('radio', { name: /Resolver después/ }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(review.getByRole('button', { name: 'Continuar' }));

  const confirm = within((await screen.findByRole('textbox', { name: 'Motivo (opcional)' })).closest('[role="dialog"]')!);
  fireEvent.click(confirm.getByRole('button', { name: 'Asignar' }));
  await waitFor(() => expect(onSubmit).toHaveBeenCalledOnce());
  expect(onClose).not.toHaveBeenCalled();

  await waitFor(() => expect(form().getByRole('button', { name: 'Asignar' })).toHaveProperty('disabled', false));
  fireEvent.click(form().getByRole('button', { name: 'Asignar' }));
  const repeated = within(await screen.findByRole('dialog', { name: 'Cuentas para los accesos' }));
  const repeatedChoice = within(repeated.getByRole('radiogroup', { name: 'Resolución de Créditos / Directorio' }));
  expect(repeatedChoice.getByRole('radio', { name: /Resolver después/ }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(repeated.getByRole('button', { name: 'Continuar' }));
  const finalConfirm = within((await screen.findByRole('textbox', { name: 'Motivo (opcional)' })).closest('[role="dialog"]')!);
  fireEvent.click(finalConfirm.getByRole('button', { name: 'Asignar' }));
  await waitFor(() => expect(onClose).toHaveBeenCalledOnce());
  expect(onSubmit).toHaveBeenLastCalledWith(expect.objectContaining({
    structure: expect.objectContaining({ id: 'squad' }), role: expect.objectContaining({ id: 'role' }),
    logicalAccountDecisions: [{ applicationId: 'app', connectorId: 'connector', isReturn: false,
      previewVersion: 'version-cuenta', mode: 'Deferred' }],
  }));
});
