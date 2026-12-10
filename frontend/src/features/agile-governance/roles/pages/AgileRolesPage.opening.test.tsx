// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { BreadcrumbActionsProvider } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { AgileRoleDetail } from '../domain/agileRole.types';
import * as repository from '../api/agileRolesRepository';
import { AgileRolesPage } from './AgileRolesPage';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: () => true,
  useGrantedResourcePermissions: () => ['AgileRole.Read', 'AgileRole.Create', 'AgileRole.UpdateAttributes'],
}));
const item: AgileRoleDetail = { id: '11111111-1111-4111-8111-111111111111', code: 'QA', name: 'Rol remoto',
  description: 'Descripción original', status: 'Activo', rowVersion: 'original', validFrom: null, validTo: null,
  assignmentCount: 0, technicalRoles: [], technicalPermissions: [], governedOperations: [], pendingOperations: [] };
const clients: QueryClient[] = [];
beforeEach(() => {
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
  vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it.each(['view', 'edit'] as const)('abre un ID fuera de la página en %s con un GET y conserva el borrador', async mode => {
  vi.spyOn(repository, 'listAgileRoles').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
  const read = vi.spyOn(repository, 'getAgileRole').mockResolvedValue(item);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  client.setQueryData(DOMAIN_QUERIES.agileRoles.keys.item(item.id), { ...item, name: 'Caché vieja' });
  const router = createMemoryRouter([{ path: '/roles', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <AgileRolesPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: [{ pathname: '/roles', state: { agileRoleId: item.id, mode } }] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const description = await screen.findByDisplayValue('Descripción original') as HTMLTextAreaElement;
  expect(read).toHaveBeenCalledExactlyOnceWith(item.id, expect.any(AbortSignal));
  expect(screen.getAllByText('Rol remoto').length).toBeGreaterThan(0);
  if (mode === 'view') await user.click(screen.getByRole('button', { name: /^Editar/ }));
  await waitFor(() => expect(description.disabled).toBe(false));
  expect(read).toHaveBeenCalledTimes(1);
  fireEvent.change(description, { target: { value: 'Borrador local' } });
  read.mockResolvedValue({ ...item, name: 'Nombre aplicado', description: 'Descripción remota', rowVersion: 'posterior' });
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.agileRoles.keys.item(item.id) }); });
  expect(description.value).toBe('Borrador local');
  await waitFor(() => expect(screen.getAllByText('Nombre aplicado').length).toBeGreaterThan(0));
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(description.value).toBe('Borrador local');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(description.value).toBe('Descripción remota'));
  await user.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(router.state.location.state?.mode ?? null).toBeNull());
  await act(async () => { await router.navigate('/roles', { state: { agileRoleId: item.id, mode: 'view' } }); });
  await screen.findByDisplayValue('Descripción remota');
  expect(read).toHaveBeenCalledTimes(3);
}, 15_000);
