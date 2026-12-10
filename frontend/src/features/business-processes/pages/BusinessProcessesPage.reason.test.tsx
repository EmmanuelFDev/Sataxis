// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { BreadcrumbActionsProvider, useBreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import * as repository from '../api/businessProcessesRepository';
import { BusinessProcessesPage } from './BusinessProcessesPage';

const readAllowed = vi.hoisted(() => ({ value: true }));
vi.mock('@/features/auth/AuthContext', async (importOriginal) => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => key.startsWith('BusinessProcess.') && readAllowed.value,
}));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false,
    requiredApprovalCount: 0, operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
function HeaderActions() { return <>{useBreadcrumbActions()?.actions}</>; }
beforeEach(() => {
  readAllowed.value = true;
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});

it('bloquea el acceso directo sin permiso de consulta', () => {
  readAllowed.value = false;
  render(<BusinessProcessesPage />);
  expect(screen.getByText('No tenés permiso para consultar procesos de negocio.')).toBeTruthy();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('confirma la desactivación y conserva el Motivo de la persona', async () => {
  const item = { id: '11111111-1111-4111-8111-111111111111', code: 'PROCESO', name: 'Proceso de prueba',
    description: '', status: 'Active' as const, companyId: null, rowVersion: 'version', governedOperations: [] };
  vi.spyOn(repository, 'listBusinessProcesses').mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 10 });
  const update = vi.spyOn(repository, 'updateBusinessProcessStatus').mockResolvedValue({ ...item, status: 'Inactive' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/procesos', element: <UnsavedChangesNavigationProvider>
    <SidebarProvider><BreadcrumbActionsProvider><HeaderActions /><BusinessProcessesPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider> }], { initialEntries: ['/procesos'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await screen.findByText('Proceso de prueba');
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Desactivar'));
  expect(update).not.toHaveBeenCalled();
  const dialog = await screen.findByRole('dialog', { name: 'Desactivar proceso de negocio' });
  fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Proceso reemplazado' } });
  await user.click(within(dialog).getByRole('button', { name: 'Desactivar' }));
  await waitFor(() => expect(update).toHaveBeenCalledWith(item, 'Inactive', 'Proceso reemplazado'));
  client.clear();
});

it('espera el Proceso actual antes de editar y conserva el borrador durante un refresco', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const before = { id, code: 'PROCESO', name: 'Nombre anterior', description: 'Anterior',
    status: 'Active' as const, companyId: null, rowVersion: 'version-anterior', governedOperations: [] };
  const current = { ...before, name: 'Nombre actual', rowVersion: 'version-actual' };
  vi.spyOn(repository, 'listBusinessProcesses').mockResolvedValue({ items: [current], total: 1, page: 1, pageSize: 10 });
  let resolve!: (item: typeof current) => void;
  vi.spyOn(api, 'get').mockReturnValue(new Promise<typeof current>(done => { resolve = done; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(DOMAIN_QUERIES.businessProcesses.keys.item(id), before);
  const router = createMemoryRouter([{ path: '/procesos', element: <UnsavedChangesNavigationProvider>
    <SidebarProvider><BreadcrumbActionsProvider><HeaderActions /><BusinessProcessesPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider> }], { initialEntries: ['/procesos'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await screen.findByText('Nombre actual');
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Editar'));
  await waitFor(() => expect(resolve).toBeTypeOf('function'));
  expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull();
  await act(async () => resolve(current));
  const name = await screen.findByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe('Nombre actual');
  fireEvent.change(name, { target: { value: 'Borrador' } });
  act(() => client.setQueryData(DOMAIN_QUERIES.businessProcesses.keys.item(id), { ...current, name: 'Refresco', rowVersion: 'posterior' }));
  expect(name.value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(name.value).toBe('Borrador');
  client.clear();
});
