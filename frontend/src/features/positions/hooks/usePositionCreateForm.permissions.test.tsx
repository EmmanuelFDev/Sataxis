// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import * as repository from '../api/positionsRepository';
import { usePositionCreateForm } from './usePositionCreateForm';

const actor = vi.hoisted(() => ({ grants: new Set(['Position.Read', 'Position.Create', 'Position.AddLaborRole']) }));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => actor.grants.has(key),
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Hidden', requiredApprovalCount: 0 }),
}));

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

const laborRoleId = '22222222-2222-4222-8222-222222222222';

function Form() {
  const form = usePositionCreateForm();
  return <CreateDetailPanel onSave={form.handleSave} savePermissionDenied={form.savePermissionDenied}>
    <label>Nombre<input value={form.formData.name} onChange={event => form.setFormData(data => ({
      ...data, code: 'POSICION', name: event.target.value,
    }))} /></label>
    <label>Rol laboral<input type="checkbox" checked={form.formData.laborRoleIds.includes(laborRoleId)}
      onChange={event => form.setFormData(data => ({ ...data, laborRoleIds: event.target.checked ? [laborRoleId] : [] }))} /></label>
    <SataxisDialogHost />
  </CreateDetailPanel>;
}

it('recupera el alta de una Posición con su Rol Laboral al restituir el permiso de asociarlo', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const create = vi.spyOn(repository, 'createPositionLaborRoleModel').mockRejectedValue(new Error('Fallo controlado'));
  const tree = () => <MemoryRouter><QueryClientProvider client={client}><Form /></QueryClientProvider></MemoryRouter>;
  const view = render(tree());
  fireEvent.change(screen.getByLabelText('Nombre'), { target: { value: 'Posición conservada' } });
  fireEvent.click(screen.getByLabelText('Rol laboral'));

  actor.grants.delete('Position.AddLaborRole');
  view.rerender(tree());
  expect(screen.queryByRole('button', { name: 'Crear' })).toBeNull();
  expect(screen.getByRole('status').textContent).toContain('El borrador se conserva');
  expect(screen.getByLabelText('Rol laboral')).toHaveProperty('checked', true);
  expect(create).not.toHaveBeenCalled();

  actor.grants.delete('Position.Create');
  view.rerender(tree());
  expect(screen.getByLabelText('Nombre')).toHaveProperty('value', 'Posición conservada');
  actor.grants.add('Position.Create');
  actor.grants.add('Position.AddLaborRole');
  view.rerender(tree());
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(create.mock.calls[0]?.[0]).toEqual(expect.objectContaining({
    name: 'Posición conservada', laborRoleIds: [laborRoleId],
  })));
  await waitFor(() => expect(screen.getByRole('button', { name: 'Crear' })).toHaveProperty('disabled', false));
  expect(screen.getByLabelText('Nombre')).toHaveProperty('value', 'Posición conservada');
  expect(screen.getByLabelText('Rol laboral')).toHaveProperty('checked', true);
  client.clear();
});
