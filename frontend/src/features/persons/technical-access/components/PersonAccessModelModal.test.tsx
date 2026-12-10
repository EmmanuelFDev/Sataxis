// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { PersonAccessModelModal } from './PersonAccessModelModal';

const policy = vi.hoisted(() => ({ mode: 'Optional' as OperationReasonMode, requiredByApproval: false }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: policy.mode,
    operationReasonRequiredByApproval: policy.requiredByApproval }),
}));
afterEach(cleanup);

it.each(['Optional', 'Hidden'] as const)('sincroniza sin Motivo cuando la política está en %s', async mode => {
  policy.mode = mode;
  policy.requiredByApproval = false;
  const confirm = vi.fn().mockResolvedValue(true);
  const close = vi.fn();
  render(<MemoryRouter><PersonAccessModelModal isOpen onClose={close} personName="Ana"
    isSubmitting={false} accounts={[]} onConfirm={confirm} /></MemoryRouter>);
  expect(Boolean(screen.queryByRole('textbox', { name: 'Motivo (opcional)' }))).toBe(mode === 'Optional');
  fireEvent.click(screen.getByRole('button', { name: 'Sincronizar' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
  expect(confirm).toHaveBeenCalledWith({ reason: '', applicationScope: 'LinkedApplications', accountIds: null });
});

it('pide Motivo en la confirmación cuando la sincronización necesita aprobación', async () => {
  policy.mode = 'Required';
  policy.requiredByApproval = true;
  const confirm = vi.fn().mockResolvedValue(true);
  render(<MemoryRouter><PersonAccessModelModal isOpen onClose={() => {}} personName="Ana"
    isSubmitting={false} accounts={[]} onConfirm={confirm} /></MemoryRouter>);
  const submit = screen.getByRole('button', { name: 'Sincronizar' });
  fireEvent.click(submit);
  expect(confirm).not.toHaveBeenCalled();
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisión de accesos' } });
  fireEvent.click(submit);
  await waitFor(() => expect(confirm).toHaveBeenCalledWith({
    reason: 'Revisión de accesos', applicationScope: 'LinkedApplications', accountIds: null,
  }));
});

it('mantiene compacto el modal y desplaza sólo el listado de Cuentas', () => {
  policy.mode = 'Optional';
  policy.requiredByApproval = false;
  render(<MemoryRouter><PersonAccessModelModal isOpen onClose={() => {}} personName="Ana"
    isSubmitting={false} accounts={[{
      id: '11111111-1111-4111-8111-111111111111',
      username: 'ana.sql',
      technicalPlatform: 'SQL Server',
    }]} onConfirm={vi.fn().mockResolvedValue(true)} /></MemoryRouter>);

  const dialog = screen.getByRole('dialog', { name: 'Sincronizar accesos' });
  expect(dialog.className).toContain('max-h-[72vh]');

  fireEvent.click(screen.getByRole('radio', { name: 'Elegir Cuentas' }));
  const accountRow = screen.getByText('ana.sql');
  const accountList = Array.from(dialog.querySelectorAll<HTMLElement>('[style]'))
    .find(element => element.style.maxHeight === '200px' && element.contains(accountRow));

  expect(accountList).toBeTruthy();
  expect(accountList?.closest('[role="dialog"]')).toBe(dialog);
});
