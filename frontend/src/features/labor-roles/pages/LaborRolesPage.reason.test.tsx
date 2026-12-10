// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { BreadcrumbActionsProvider, useBreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import * as repository from '../api/laborRolesRepository';
import { LaborRolesPage } from './LaborRolesPage';

const actor = vi.hoisted(() => ({ grants: ['LaborRole.Read', 'LaborRole.Deactivate'] }));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => actor.grants.includes(key),
  useGrantedResourcePermissions: () => actor.grants,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false,
    requiredApprovalCount: 0, operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
function HeaderActions() { return <>{useBreadcrumbActions()?.actions}</>; }
beforeEach(() => {
  actor.grants = ['LaborRole.Read', 'LaborRole.Deactivate'];
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});

it('mantiene visible el alta abierta al perder Crear y retira la acción del catálogo', async () => {
  actor.grants = ['LaborRole.Read', 'LaborRole.Create'];
  vi.spyOn(repository, 'listLaborRoles').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
  let refreshGrants: () => void;
  function Catalog() {
    const [, renderCatalog] = useState(0);
    refreshGrants = () => renderCatalog(count => count + 1);
    return <><HeaderActions /><LaborRolesPage /><SataxisDialogHost /></>;
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/roles', element: <UnsavedChangesNavigationProvider>
    <SidebarProvider><BreadcrumbActionsProvider><Catalog /></BreadcrumbActionsProvider></SidebarProvider>
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/roles'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  fireEvent.click(await screen.findByRole('button', { name: 'Crear rol laboral' }));
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  fireEvent.change(name, { target: { value: 'Rol sin guardar' } });
  act(() => { actor.grants = ['LaborRole.Read']; refreshGrants(); });
  expect(screen.getByRole('textbox', { name: /^Nombre/ })).toHaveProperty('value', 'Rol sin guardar');
  expect(name).toHaveProperty('disabled', true);
  expect(screen.queryByRole('button', { name: 'Crear rol laboral' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Crear' })).toBeNull();
  act(() => { actor.grants = ['LaborRole.Read', 'LaborRole.Create']; refreshGrants(); });
  expect(screen.getByRole('textbox', { name: /^Nombre/ })).toHaveProperty('value', 'Rol sin guardar');
  expect(screen.getByRole('textbox', { name: /^Nombre/ })).toHaveProperty('disabled', false);
  expect(screen.getByRole('button', { name: 'Crear' })).toHaveProperty('disabled', false);
  client.clear();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('confirma la desactivación y envía el Motivo escrito por la persona', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const item = { id, code: 'ROL', name: 'Rol de prueba', description: '', criticality: 'Medium', status: 'Active',
    deletionPending: false, deletionTaskId: null, modelChangePending: false, modelChangeTaskId: null,
    governedOperations: [] };
  const detail = { ...item, rowVersion: 'version', technicalRoles: [], technicalPermissions: [],
    technicalRoleRemovalPendingIds: [], technicalPermissionRemovalPendingIds: [] };
  vi.spyOn(repository, 'listLaborRoles').mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 10 });
  vi.spyOn(repository, 'getLaborRoleModel').mockResolvedValue(detail);
  const update = vi.spyOn(repository, 'updateLaborRoleModel').mockResolvedValue({ ...detail, status: 'Inactive' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/roles', element: <UnsavedChangesNavigationProvider>
    <SidebarProvider><BreadcrumbActionsProvider><HeaderActions /><LaborRolesPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider> }], { initialEntries: ['/roles'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await screen.findByText('Rol de prueba');
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Desactivar'));
  expect(update).not.toHaveBeenCalled();
  const dialog = await screen.findByRole('dialog', { name: 'Desactivar rol laboral' });
  fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'El rol dejó de usarse' } });
  await user.click(within(dialog).getByRole('button', { name: 'Desactivar' }));
  await waitFor(() => expect(update).toHaveBeenCalledWith(id,
    expect.objectContaining({ status: 'Inactive', reason: 'El rol dejó de usarse' }), expect.anything()));
  client.clear();
});
