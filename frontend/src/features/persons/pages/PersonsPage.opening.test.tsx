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
import type { Person } from '../domain/types/personTypes';
import * as repository from '../api/peopleRepository';
import { PersonsPage } from './PersonsPage';
import { OrgTreePersonsTable } from '@/features/org-tree/components/detail/OrgTreePersonsTable';
import type { OrgTreeNode } from '@/features/org-tree/domain/orgTreeTypes';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: () => true,
  useGrantedResourcePermissions: () => [],
}));
const item: Person = { id: '11111111-1111-4111-8111-111111111111', employeeNumber: 'QA', firstName: 'Ana', lastName: 'Prueba',
  visibleName: 'Ana Prueba', fullName: 'Ana Prueba', email: 'ana@example.test', documentNumber: null,
  employmentType: 'Employee', employmentStatus: 'Active', hireDate: null, terminationDate: null,
  companyId: null, costCenterId: null, notes: '', primaryPosition: null,
  createdAt: '', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, rowVersion: 'original', governedOperations: [], pendingOperations: [] };

beforeEach(() => {
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it.each([
  ['catálogo', 'view'], ['catálogo', 'edit'], ['organigrama', 'view'], ['organigrama', 'edit'],
] as const)('abre Identidad desde %s en %s con una lectura y protege su borrador', async (surface, mode) => {
  vi.spyOn(repository, 'listPeople').mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 10 });
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  let finish!: (value: Person) => void;
  const read = vi.spyOn(api, 'get').mockImplementationOnce(() => new Promise(resolve => { finish = resolve; }))
    .mockResolvedValue({ ...item, firstName: 'Remota', rowVersion: 'posterior' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(DOMAIN_QUERIES.persons.keys.item(item.id), { ...item, firstName: 'Caché' });
  const node: OrgTreeNode = { key: 'unit:qa', id: item.id, parentKey: null, sourceType: 'organizationUnit', type: 'Unidad',
    typeCode: null, code: 'UNIDAD', name: 'Unidad', label: 'Unidad', status: 'Active',
    governedOperations: [], personCount: 1, childCount: 0, children: [] };
  const router = createMemoryRouter([{ path: '/identidades', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      {surface === 'catálogo' ? <PersonsPage /> : <OrgTreePersonsTable node={node} onTotalChange={() => {}} />}<SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: [{ pathname: '/identidades', state: surface === 'catálogo' ? { personId: item.id, mode }
    : { orgTreePersonId: item.id, orgTreePersonNodeKey: node.key, orgTreePersonMode: mode } }] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await waitFor(() => expect(read).toHaveBeenCalledTimes(1));
  expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull();
  await act(async () => finish(item));
  await screen.findByRole('textbox', { name: /^Nombre/ });
  const currentName = () => screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  expect(currentName().value).toBe('Ana');
  if (mode === 'view') await user.click(screen.getByRole('button', { name: /^Editar/ }));
  await waitFor(() => expect(currentName().disabled).toBe(false));
  expect(read.mock.calls.filter(([entity]) => entity === 'persons')).toHaveLength(1);
  fireEvent.change(currentName(), { target: { value: 'Borrador' } });
  await act(async () => client.invalidateQueries({ queryKey: DOMAIN_QUERIES.persons.keys.item(item.id) }));
  expect(currentName().value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(currentName().value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(currentName().value).toBe('Remota'));
  await user.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Cerrar detalle' })).toBeNull());
  await waitFor(() => expect((surface === 'catálogo'
    ? router.state.location.state?.personId : router.state.location.state?.orgTreePersonId) ?? null).toBeNull());
  await user.click(screen.getByText('QA', { exact: true }));
  await waitFor(() => expect(surface === 'catálogo'
    ? router.state.location.state?.personId : router.state.location.state?.orgTreePersonId).toBe(item.id));
  await screen.findByRole('textbox', { name: /^Nombre/ }, { timeout: 5000 });
  expect(read.mock.calls.filter(([entity]) => entity === 'persons')).toHaveLength(3);
  await act(async () => client.clear());
  router.dispose();
  // Incluye lectura, edición, refresco, dos descartes y reapertura con los controles reales.
}, 20_000);

it.each(['view', 'edit', 'dirty'] as const)('cambiar de Identidad conserva el destino y una lectura por ficha (%s)', async mode => {
  const other: Person = { ...item, id: '22222222-2222-4222-8222-222222222222',
    employeeNumber: 'OTRA', firstName: 'Beatriz', lastName: 'Destino', fullName: 'Beatriz Destino', visibleName: 'Beatriz Destino' };
  vi.spyOn(repository, 'listPeople').mockResolvedValue({ items: [item, other], total: 2, page: 1, pageSize: 10 });
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  const read = vi.spyOn(api, 'get').mockImplementation(async (_entity, id) => id === other.id ? other : item);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([{ path: '/persons', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <PersonsPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: [{ pathname: '/persons', state: { personId: item.id, mode: mode === 'view' ? 'view' : 'edit' } }] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  if (mode === 'dirty') {
    fireEvent.change(name, { target: { value: 'Borrador de Ana' } });
  }
  await act(async () => { await router.navigate('/persons', { state: { personId: other.id, mode: 'view' } }); });
  if (mode === 'dirty') {
    await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
    await waitFor(() => expect(router.state.location.state.personId).toBe(item.id));
    expect(name.value).toBe('Borrador de Ana');
    expect(read.mock.calls.filter(([entity, id]) => entity === 'persons' && id === other.id)).toHaveLength(0);
    await act(async () => { await router.navigate('/persons', { state: { personId: other.id, mode: 'view' } }); });
    await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  }
  await waitFor(() => {
    expect(router.state.location.state.personId).toBe(other.id);
    expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Beatriz');
  });
  expect(read.mock.calls.filter(([entity, id]) => entity === 'persons' && id === item.id)).toHaveLength(1);
  expect(read.mock.calls.filter(([entity, id]) => entity === 'persons' && id === other.id)).toHaveLength(1);
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  await act(async () => client.clear());
  router.dispose();
});
