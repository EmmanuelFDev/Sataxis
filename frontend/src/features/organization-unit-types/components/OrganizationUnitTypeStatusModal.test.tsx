// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import { ModelActionReasonModal } from '@/shared/governed-operations/ModelActionReasonModal';

const policy = vi.hoisted(() => ({ mode: 'Optional' as OperationReasonMode, count: 0 }));
const readPreview = vi.hoisted(() => vi.fn());
vi.mock('@/shared/governed-operations/approvalPreview', async importOriginal => ({
  ...await importOriginal<typeof import('@/shared/governed-operations/approvalPreview')>(),
  readCatalogApprovalPreview: readPreview,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: policy.mode,
    requiredApprovalCount: policy.count,
    operationReasonRequiredByApproval: policy.mode === 'Required' }),
}));
const item = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'original', code: 'T',
  name: 'Tipo', description: '', companyId: null, status: 'Active' as const };
afterEach(() => { cleanup(); policy.mode = 'Optional'; policy.count = 0; readPreview.mockReset(); });

function renderModal(onClose: () => void, onSave: () => Promise<boolean>) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  return render(<QueryClientProvider client={client}>
    <ModelActionReasonModal item={item} entityType="OrganizationUnitType" entityLabel="tipo de unidad" onClose={onClose} onSave={onSave} />
    <SataxisDialogHost />
  </QueryClientProvider>);
}

it('conserva el motivo al seguir editando y luego envía el texto humano', async () => {
  const onClose = vi.fn();
  const onSave = vi.fn().mockResolvedValue(true);
  policy.mode = 'Required';
  renderModal(onClose, onSave);
  const user = userEvent.setup();
  expect((screen.getByRole('button', { name: 'Desactivar' }) as HTMLButtonElement).disabled).toBe(true);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Cambio solicitado' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Cambio solicitado');
  await user.click(screen.getByRole('button', { name: 'Desactivar' }));
  await waitFor(() => expect(onSave).toHaveBeenCalledWith(item, 'Cambio solicitado'));
  expect(onClose).toHaveBeenCalledOnce();
});

it('en modo oculto confirma sin generar motivo y conserva la versión original', async () => {
  const onSave = vi.fn().mockResolvedValue(true);
  policy.mode = 'Hidden';
  renderModal(vi.fn(), onSave);
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  await userEvent.setup().click(screen.getByRole('button', { name: 'Desactivar' }));
  await waitFor(() => expect(onSave).toHaveBeenCalledWith(item, null));
});

it('mantiene el motivo si falla el guardado', async () => {
  const onClose = vi.fn();
  const onSave = vi.fn().mockResolvedValue(false);
  renderModal(onClose, onSave);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Motivo conservado' } });
  await userEvent.setup().click(screen.getByRole('button', { name: 'Desactivar' }));
  await waitFor(() => expect(onSave).toHaveBeenCalledOnce());
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Motivo conservado');
  expect(onClose).not.toHaveBeenCalled();
});

it('conserva el motivo si falla la consulta y confirma con la vista previa de la misma versión', async () => {
  policy.count = 1;
  readPreview.mockRejectedValueOnce(new Error('Vista previa no disponible')).mockResolvedValueOnce({
    flows: [{ operation: 'Desactivar tipo de unidad', policy: 'Política vigente', configuredLevelCount: 1,
      requiredDecisionCount: 1, issue: null, allowMultipleFunctions: false, assignees: [
        { level: 1, label: 'Usuario elegido', username: 'ana', personName: 'Ana García', group: null },
      ] }],
  });
  const onSave = vi.fn().mockResolvedValue(true);
  renderModal(vi.fn(), onSave);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Desactivar tipo obsoleto' } });
  expect(await screen.findByText('Vista previa no disponible')).toBeTruthy();
  const submit = screen.getByRole('button', { name: 'Desactivar' }) as HTMLButtonElement;
  expect(submit.disabled).toBe(true);
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Reintentar' }));
  expect(await screen.findByText(/Ana García/)).toBeTruthy();
  expect(readPreview).toHaveBeenLastCalledWith(
    'OrganizationUnitType', item.id, 'Deactivate', item.rowVersion, expect.any(AbortSignal),
  );
  await user.click(submit);
  expect(onSave).toHaveBeenCalledWith(item, 'Desactivar tipo obsoleto');
});
