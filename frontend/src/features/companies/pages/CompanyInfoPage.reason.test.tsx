// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { BreadcrumbActionsProvider, useBreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api, ApiError } from '@/services/api';
import { CompanyInfoPage } from './CompanyInfoPage';
import { isGovernedOperationQuery } from '@/shared/governed-operations/governedOperationQuery';

const readAllowed = vi.hoisted(() => ({ value: true }));
vi.mock('@/features/auth/AuthContext', async (importOriginal) => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => key.startsWith('Company.') && readAllowed.value,
}));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, operationReasonMode: 'Required',
    operationReasonRequiredByApproval: true }),
}));
function HeaderActions() { return <>{useBreadcrumbActions()?.actions}</>; }
const company = { id: '11111111-1111-4111-8111-111111111111', code: 'EMPRESA', name: 'Original', legalName: '',
  taxId: null, description: '', rowVersion: 'version-original' };
beforeEach(() => {
  readAllowed.value = true;
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});

it('bloquea el acceso directo sin permiso de consulta', () => {
  readAllowed.value = false;
  render(<CompanyInfoPage />);
  expect(screen.getByText('No tenés permiso para consultar la Empresa.')).toBeTruthy();
});

it.each([true, false])('conserva atributos, Motivo y versión al recibir un conflicto de admisión sin reenviar (ficha visible %s)', async (visible) => {
  vi.spyOn(api, 'list').mockResolvedValue({ items: [company], total: 1, page: 1, pageSize: 10 });
  const save = vi.spyOn(api, 'raw').mockRejectedValue(new ApiError(409, 'Propuesta incompatible', {
    conflictCause: 'IncompatibleProposal',
    blockingOperation: visible ? { id: '3fceb4ce-c758-4a2d-a6ee-254b37c51945', kind: 'model', phase: 'PendingApproval' } : null,
  }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/empresa', element:
    <UnsavedChangesNavigationProvider><BreadcrumbActionsProvider><HeaderActions />
      <CompanyInfoPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/empresa'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  fireEvent.change(name, { target: { value: 'Borrador' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisión' } });
  await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledOnce());
  vi.mocked(api.list).mockResolvedValue({ items: [{ ...company, name: 'Ajena', rowVersion: 'otra' }], total: 1, page: 1, pageSize: 10 });
  if (visible) {
    const link = await screen.findByRole('link', { name: 'Ver ficha en otra pestaña' });
    expect(link.getAttribute('target')).toBe('_blank');
    expect(link.getAttribute('href')).toBe('/access-change-tasks?blockingTask=3fceb4ce-c758-4a2d-a6ee-254b37c51945&kind=model');
  } else {
    expect(screen.queryByRole('link', { name: 'Ver ficha en otra pestaña' })).toBeNull();
  }
  await client.invalidateQueries({ predicate: isGovernedOperationQuery, refetchType: 'active' });
  expect((name as HTMLInputElement).value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const again = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(again).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Revisión');
  expect(save).toHaveBeenCalledOnce();
  await user.click(within(again).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledTimes(2));
  expect(JSON.parse(String(save.mock.calls[1][1]?.body)).rowVersion).toBe('version-original');
  client.clear();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('exige motivo, conserva el borrador y envía el motivo fuera de los atributos', async () => {
  vi.spyOn(api, 'list').mockResolvedValue({ items: [company], total: 1, page: 1, pageSize: 10 });
  const save = vi.spyOn(api, 'raw').mockResolvedValue({ ...company, name: 'Nueva', governedTask: null });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/empresa', element:
    <UnsavedChangesNavigationProvider><BreadcrumbActionsProvider><HeaderActions />
      <CompanyInfoPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/empresa'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  expect(name.hasAttribute('disabled')).toBe(false);
  expect(screen.queryByRole('button', { name: 'Editar información' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  fireEvent.change(name, { target: { value: 'Nueva' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  let confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect(within(confirmation).getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(true);
  expect(save).not.toHaveBeenCalled();
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Decisión acordada' } });
  await user.click(within(confirmation).getByRole('button', { name: 'Volver' }));
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(confirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Decisión acordada');
  await user.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledOnce());
  const body = JSON.parse(String(save.mock.calls[0][1]?.body));
  expect(body.operationReason).toBe('Decisión acordada');
  expect(body.changes).toEqual({ name: 'Nueva' });
  expect(body.rowVersion).toBe('version-original');
  client.clear();
});

it('no descarta un Motivo cuando se revierten todos los cambios de Empresa', async () => {
  vi.spyOn(api, 'list').mockResolvedValue({ items: [company], total: 1, page: 1, pageSize: 10 });
  const save = vi.spyOn(api, 'raw');
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/empresa', element:
    <UnsavedChangesNavigationProvider><BreadcrumbActionsProvider><HeaderActions />
      <CompanyInfoPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/empresa'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  fireEvent.change(name, { target: { value: 'Temporal' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Motivo pendiente' } });
  await user.click(within(confirmation).getByRole('button', { name: 'Volver' }));
  fireEvent.change(name, { target: { value: 'Original' } });
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(save).not.toHaveBeenCalled();
  fireEvent.change(name, { target: { value: 'Otra modificación' } });
  await user.click(screen.getByRole('button', { name: 'Guardar' }));
  const reopenedConfirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(reopenedConfirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Motivo pendiente');
  client.clear();
});

it('Cancelar protege el borrador y restaura el estado original al confirmar el descarte', async () => {
  vi.spyOn(api, 'list').mockResolvedValue({ items: [company], total: 1, page: 1, pageSize: 10 });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/empresa', element:
    <UnsavedChangesNavigationProvider><BreadcrumbActionsProvider>
      <CompanyInfoPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/empresa'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  fireEvent.change(name, { target: { value: 'Borrador' } });

  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  let discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect((name as HTMLInputElement).value).toBe('Borrador');

  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Descartar' }));
  expect((name as HTMLInputElement).value).toBe('Original');
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Cancelar' })).toBeNull();
  client.clear();
});

it('actualiza la ficha montada cuando el Worker aplica un cambio gobernado', async () => {
  let currentName = 'Original';
  const list = vi.spyOn(api, 'list').mockImplementation(async () => ({
    items: [{ ...company, name: currentName }], total: 1, page: 1, pageSize: 10,
  }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/empresa', element:
    <UnsavedChangesNavigationProvider><BreadcrumbActionsProvider>
      <CompanyInfoPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/empresa'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  expect((name as HTMLInputElement).value).toBe('Original');

  currentName = 'Aplicado por Worker';
  await client.invalidateQueries({ predicate: isGovernedOperationQuery, refetchType: 'active' });
  await waitFor(() => expect((name as HTMLInputElement).value).toBe('Aplicado por Worker'));
  expect(list).toHaveBeenCalledTimes(2);
  client.clear();
});
