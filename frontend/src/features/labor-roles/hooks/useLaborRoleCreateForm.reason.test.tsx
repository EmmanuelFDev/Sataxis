// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import * as repository from '../api/laborRolesRepository';
import { useLaborRoleCreateForm } from './useLaborRoleCreateForm';
import { useLaborRoleUpdateForm } from './useLaborRoleUpdateForm';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';

const policy = vi.hoisted(() => ({ mode: 'Optional' as 'Optional' | 'Required' | 'Hidden' }));
const permissions = vi.hoisted(() => ({ keys: ['LaborRole.Read', 'LaborRole.Create'] }));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useGrantedResourcePermissions: () => permissions.keys,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false,
    requiredApprovalCount: policy.mode === 'Required' ? 1 : 0, operationReasonMode: policy.mode,
    operationReasonRequiredByApproval: policy.mode === 'Required' }),
}));
afterEach(() => { cleanup(); vi.restoreAllMocks(); permissions.keys = ['LaborRole.Read', 'LaborRole.Create']; });

const detail = {
  id: '11111111-1111-4111-8111-111111111111', code: 'ROL', name: 'Rol', description: '', criticality: 'Medium',
  status: 'Active', rowVersion: 'version', technicalRoles: [], technicalPermissions: [], deletionPending: false,
  deletionTaskId: null, modelChangePending: false, modelChangeTaskId: null, governedOperations: [],
  technicalRoleRemovalPendingIds: [], technicalPermissionRemovalPendingIds: [],
};
const technicalRoleId = '22222222-2222-4222-8222-222222222222';

function Form() {
  const form = useLaborRoleCreateForm();
  return <>
    <label>Código<input value={form.formData.code} onChange={event => form.setFormData(x => ({ ...x, code: event.target.value }))} /></label>
    <label>Nombre<input value={form.formData.name} onChange={event => form.setFormData(x => ({ ...x, name: event.target.value }))} /></label>
    <button onClick={() => void form.handleSave()}>Crear</button><SataxisDialogHost />
  </>;
}

it.each(['Optional', 'Required', 'Hidden'] as const)('pide el Motivo en la confirmación de alta según %s', async mode => {
  policy.mode = mode;
  const create = vi.spyOn(repository, 'createLaborRoleModel').mockResolvedValue(detail);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider><Form />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  fireEvent.change(screen.getByLabelText('Código'), { target: { value: 'ROL' } });
  fireEvent.change(screen.getByLabelText('Nombre'), { target: { value: 'Rol' } });
  fireEvent.click(screen.getByRole('button', { name: 'Crear' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  const field = within(dialog).queryByRole('textbox', { name: /^Motivo/ });
  if (mode === 'Hidden') expect(field).toBeNull();
  else {
    expect(field).toBeTruthy();
    if (mode === 'Required') expect(within(dialog).getByRole('button', { name: 'Crear' }).hasAttribute('disabled')).toBe(true);
    fireEvent.change(field!, { target: { value: 'Pedido del área' } });
  }
  fireEvent.click(within(dialog).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(create).toHaveBeenCalledTimes(1));
  expect(create.mock.calls[0][0].reason).toBe(mode === 'Hidden' ? null : 'Pedido del área');
  client.clear();
});

function CompoundForm({ creating }: { creating: boolean }) {
  const form = useLaborRoleCreateForm();
  const edit = useLaborRoleUpdateForm(detail, { isEditing: !creating });
  const draft = creating ? form : edit;
  const fields = <>
    <label>Código<input value={draft.formData.code} onChange={event => draft.setFormData(data => ({ ...data, code: event.target.value }))} /></label>
    <label>Nombre<input value={draft.formData.name} onChange={event => draft.setFormData(data => ({ ...data, name: event.target.value }))} /></label>
    <label>Rol técnico<input type="checkbox" checked={draft.formData.technicalRoleIds.includes(technicalRoleId)}
      onChange={event => draft.setFormData(data => ({ ...data, technicalRoleIds: event.target.checked ? [technicalRoleId] : [] }))} /></label>
  </>;
  return <>
    {creating ? <CreateDetailPanel onSave={form.handleSave} savePermissionDenied={form.savePermissionDenied}>{fields}</CreateDetailPanel>
      : <EditableDetailPanel item={detail} isEditing saveLabel="Guardar" onSave={() => edit.handleSave()}
        savePermissionDenied={edit.savePermissionDenied}>{() => fields}</EditableDetailPanel>}
    <Link to="/otra">Cambiar de página</Link><SataxisDialogHost />
  </>;
}

it.each([true, false])('conserva el borrador compuesto durante revocación (alta=%s)', async creating => {
  policy.mode = 'Hidden';
  const writeGrant = creating ? 'LaborRole.Create' : 'LaborRole.UpdateAttributes';
  permissions.keys = ['LaborRole.Read', writeGrant, 'LaborRole.ChangeTechnicalComposition'];
  const update = vi.spyOn(repository, 'updateLaborRoleModel').mockResolvedValue(detail);
  const create = vi.spyOn(repository, 'createLaborRoleModel').mockResolvedValue(detail);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  let refreshGrants: () => void;
  function Harness() {
    const [, rerender] = useState(0);
    refreshGrants = () => rerender(count => count + 1);
    return <UnsavedChangesNavigationProvider><CompoundForm creating={creating} /></UnsavedChangesNavigationProvider>;
  }
  const router = createMemoryRouter([
    { path: '/', element: <Harness /> },
    { path: '/otra', element: <p>Otra página</p> },
  ]);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  fireEvent.change(screen.getByLabelText('Código'), { target: { value: 'ROL' } });
  fireEvent.change(screen.getByLabelText('Nombre'), { target: { value: 'Nombre conservado' } });
  fireEvent.click(screen.getByLabelText('Rol técnico'));
  const action = creating ? 'Crear' : 'Guardar';
  const dialogName = creating ? 'Confirmar alta' : 'Confirmar cambios';
  fireEvent.click(screen.getByRole('button', { name: action }));
  const confirmation = await screen.findByRole('dialog', { name: dialogName });

  act(() => {
    permissions.keys = ['LaborRole.Read', writeGrant];
    refreshGrants();
  });
  fireEvent.click(within(confirmation).getByRole('button', { name: action }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: dialogName })).toBeNull());
  expect(screen.queryByRole('button', { name: action })).toBeNull();
  expect(update).not.toHaveBeenCalled();
  expect(create).not.toHaveBeenCalled();

  fireEvent.click(screen.getByRole('link', { name: 'Cambiar de página' }));
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(screen.queryByText('Otra página')).toBeNull();
  expect(screen.getByLabelText('Rol técnico')).toHaveProperty('checked', true);
  expect(screen.getByLabelText('Nombre')).toHaveProperty('value', 'Nombre conservado');

  act(() => {
    permissions.keys = ['LaborRole.Read', writeGrant, 'LaborRole.ChangeTechnicalComposition'];
    refreshGrants();
  });
  fireEvent.click(screen.getByRole('button', { name: action }));
  const retry = await screen.findByRole('dialog', { name: dialogName });
  fireEvent.click(within(retry).getByRole('button', { name: action }));
  if (creating) await waitFor(() => expect(create.mock.calls[0]?.[0]).toEqual(expect.objectContaining({
    name: 'Nombre conservado', technicalRoleIds: [technicalRoleId],
  })));
  else await waitFor(() => expect(update).toHaveBeenCalledWith(detail.id, expect.objectContaining({
    rowVersion: detail.rowVersion, name: 'Nombre conservado', technicalRoleIds: [technicalRoleId],
  }), expect.objectContaining({ rowVersion: detail.rowVersion })));
  client.clear();
});
