// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createBrowserRouter, createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { Toaster, toast } from 'sonner';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useCatalogEntityNavigation } from '@/shared/hooks/useCatalogEntityNavigation';
import { BreadcrumbActionsProvider } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { organizationUnitDtoSchema } from '../api/organizationUnitSchemas';
import { OrgUnitsPage } from './OrgUnitsPage';

const grants = vi.hoisted(() => ['OrganizationUnit.Read', 'OrganizationUnit.UpdateAttributes', 'OrganizationUnitType.Read']);
vi.mock('@/features/auth/AuthContext', async importActual => ({
  ...await importActual<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => grants.includes(key),
  useGrantedResourcePermissions: () => grants,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

const unit = organizationUnitDtoSchema.parse({
  id: '11111111-1111-4111-8111-111111111111', code: 'QA', name: 'Unidad QA', description: 'Original',
  organizationUnitTypeId: '22222222-2222-4222-8222-222222222222', typeCode: 'TIPO', typeName: 'Tipo QA',
  companyId: '44444444-4444-4444-8444-444444444444',
  status: 'Active', createdAt: '2026-11-05T12:00:00Z', isDeleted: false, deletionPending: false, rowVersion: 'version-original',
});
const childUnit = organizationUnitDtoSchema.parse({
  ...unit, id: '55555555-5555-4555-8555-555555555555', code: 'HIJA', name: 'Unidad dependiente QA',
  parentOrganizationUnitId: unit.id,
});
const pending = governedOperationSummarySchema.parse({
  taskId: '33333333-3333-4333-8333-333333333333', entityType: 'OrganizationUnit', operationType: 'UpdateAttributes',
  actionLabel: 'Edición', jobType: 'OrganizationTreeNodeUpdate', status: 'Queued', presentationState: 'Queued', summary: '',
  requestedAt: '2026-11-05T12:00:00Z', availableAt: '2026-11-05T12:00:00Z', isPending: true, isTerminal: false,
  blocksEntityOperations: true, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});
let remote = unit;
let client: QueryClient;
let failSave = false;
let requestBody = '';
let unitTypeStatus: 'Active' | 'Inactive' = 'Active';
let includeChildUnit = false;
const routers: ReturnType<typeof createMemoryRouter>[] = [];

beforeEach(() => {
  remote = unit; failSave = false; requestBody = ''; unitTypeStatus = 'Active'; includeChildUnit = false;
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  vi.spyOn(api, 'post').mockImplementation(async path => path === '/api/organizationunits/search'
    ? { records: includeChildUnit ? [childUnit] : [], paginationInfo: { recordCount: includeChildUnit ? 1 : 0, page: 1, size: 20 } }
    : { totalConflicts: 0, messages: [] });
  vi.spyOn(api, 'raw').mockImplementation(async (path, options) => {
    if (includeChildUnit && path.startsWith('/api/organizationtree/admin/nodes/unit/')) {
      await new Promise(resolve => setTimeout(resolve, 0));
    }
    if (options?.method === 'PATCH') {
      requestBody = String(options.body);
      if (failSave) throw new Error('La versión cambió.');
      remote = { ...unit, governedOperations: [pending], pendingOperations: [pending] };
      return { saved: false, type: 'unit', id: unit.id, governedTask: { workerDispatch: { status: 'Queued' } } };
    }
    if (path.startsWith('/api/organizationtree/admin/units/table?')) return {
      items: includeChildUnit ? [remote,childUnit] : [remote], total: includeChildUnit ? 2 : 1,
      totalCount: includeChildUnit ? 2 : 1, page: 1, pageSize: 10, persons: [],
    };
    if (path.startsWith('/api/organizationtree/admin/options/types?')) return {
      items: [{ id: unit.organizationUnitTypeId, code: 'TIPO', name: 'Tipo QA', status: unitTypeStatus }], total: 1, page: 1, pageSize: 20,
    };
    if (path.startsWith('/api/organizationtree/admin/options/parents?')) return {
      items: [], total: 0, page: 1, pageSize: 20,
    };
    if (path === `/api/organizationtree/admin/nodes/unit/${childUnit.id}`) return childUnit;
    if (path === `/api/organizationtree/admin/nodes/unit/${unit.id}`) return remote;
    if (path === `/api/organizationunitpositions/byorganizationunit/${unit.id}`) return { organizationUnitId: unit.id, positions: [] };
    throw new Error(`Ruta no prevista: ${path}`);
  });
});
afterEach(() => { cleanup(); routers.splice(0).forEach(router => router.dispose()); toast.dismiss(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function Catalog() {
  const { selectEntity } = useCatalogEntityNavigation('organizationUnitId');
  return <><button onClick={() => selectEntity(unit.id, 'edit')}>Editar unidad</button>
    <Link to="/other">Ir a otra pantalla</Link><OrgUnitsPage /><SataxisDialogHost /><Toaster /></>;
}
function open(browserHistory = false, mode: 'edit' | 'view' = 'edit') {
  const routes = [
    { path: '/organizationunits', element: <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <Catalog />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider> },
    { path: '/other', element: <p>Otra pantalla</p> },
  ];
  if (browserHistory) window.history.replaceState(null, '', '/organizationunits');
  const router = browserHistory ? createBrowserRouter(routes) : createMemoryRouter(routes,
    { initialEntries: [{ pathname: '/organizationunits', state: { organizationUnitId: unit.id, mode } }] });
  routers.push(router);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  return router;
}
async function edit() {
  const field = await screen.findByRole('textbox', { name: 'Descripción' });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(false));
  fireEvent.change(field, { target: { value: 'Borrador QA' } });
  return field as HTMLTextAreaElement;
}
async function save(reason?: string) {
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  if (reason) fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: reason } });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
}

it('el refresco pendiente del propio guardado no muestra un bloqueo de entrada ni descarta el formulario', async () => {
  open(); await edit(); await save();
  await waitFor(() => expect(requestBody).toContain('Borrador QA'));
  expect(JSON.parse(requestBody).changes).toEqual({ description: 'Borrador QA' });
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull());
  expect(screen.queryByRole('dialog', { name: 'Cambio pendiente' })).toBeNull();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('muestra el Tipo inactivo asignado y omite ese campo al editar sólo la descripción', async () => {
  unitTypeStatus = 'Inactive';
  open();
  expect((await screen.findAllByText('Tipo QA · TIPO (inactivo)')).length).toBeGreaterThan(0);
  await edit(); await save('Corregir descripción');
  await waitFor(() => expect(requestBody).toContain('Borrador QA'));
  expect(JSON.parse(requestBody).changes).toEqual({ description: 'Borrador QA' });
});

it('cerrar un guardado con historial del navegador no reabre ni bloquea la ficha durante el retroceso', async () => {
  const router = open(true);
  await screen.findByText('Unidad QA');
  fireEvent.click(screen.getByRole('button', { name: 'Editar unidad' }));
  await edit(); await save();
  await waitFor(() => expect(requestBody).toContain('Borrador QA'));
  await waitFor(() => expect(router.state.location.state?.mode).not.toBe('edit'));
  expect(screen.queryByRole('dialog', { name: 'Cambio pendiente' })).toBeNull();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  expect(screen.queryByRole('textbox', { name: 'Descripción' })).toBeNull();
  expect(vi.mocked(api.raw).mock.calls.filter(([, options]) => options?.method === 'PATCH')).toHaveLength(1);
});

it('un enlace nuevo de edición de una Unidad pendiente sigue bloqueado y pasa a consulta', async () => {
  remote = { ...unit, governedOperations: [pending] };
  const router = open();
  await screen.findByRole('dialog', { name: 'Cambio pendiente' });
  await waitFor(() => expect(router.state.location.state.mode).toBe('view'));
  expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull();
});

it('una tarea externa conserva el borrador; rechazar salir lo mantiene y aceptar permite navegar', async () => {
  open(); const field = await edit();
  remote = { ...unit, description: 'Cambio remoto', rowVersion: 'version-posterior', governedOperations: [pending] };
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.organizationUnits.keys.domain }); });
  expect(field.value).toBe('Borrador QA');
  expect(screen.queryByRole('dialog', { name: 'Cambio pendiente' })).toBeNull();
  fireEvent.click(screen.getByRole('link', { name: 'Ir a otra pantalla' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull());
  expect(field.value).toBe('Borrador QA');
  fireEvent.click(screen.getByRole('link', { name: 'Ir a otra pantalla' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Otra pantalla')).toBeTruthy();
});

it('el guardado fallido conserva el borrador y la versión original aun después de refrescar', async () => {
  open(); const field = await edit();
  remote = { ...unit, description: 'Cambio remoto', rowVersion: 'version-posterior' };
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.organizationUnits.keys.domain }); });
  failSave = true; await save('Solicitud del área');
  await waitFor(() => expect(requestBody).toContain('version-original'));
  expect(field.value).toBe('Borrador QA');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(confirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Solicitud del área');
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Volver' }));
  expect(JSON.parse(requestBody).operationReason).toBe('Solicitud del área');
  expect(JSON.parse(requestBody).changes.operationReason).toBeUndefined();
  expect(screen.getByRole('button', { name: 'Guardar cambios' })).toBeTruthy();
});

it('un formulario limpio permite salir sin consulta de descarte', async () => {
  open(); await screen.findByRole('textbox', { name: 'Descripción' });
  fireEvent.click(screen.getByRole('link', { name: 'Ir a otra pantalla' }));
  expect(await screen.findByText('Otra pantalla')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('abrir una unidad dependiente desde la ficha conserva el destino y no repite las consultas', async () => {
  const user = userEvent.setup();
  includeChildUnit = true;
  const router = open(false, 'view');
  await screen.findByRole('textbox', { name: 'Descripción' }, { timeout: 3000 });
  fireEvent.click(screen.getByRole('tab', { name: 'Unidades dependientes' }));
  const child = await screen.findByText(childUnit.name, { selector: 'span' });
  const childRow = child.closest('[role="option"]');
  expect(childRow?.getAttribute('aria-disabled')).toBe('true');
  await user.click(within(childRow!.parentElement!).getByRole('button', { name: 'Acciones' }));
  await user.click(await screen.findByText(/^Ver Unidad organizativa$/i));
  await waitFor(() => expect(router.state.location.state.organizationUnitId).toBe(childUnit.id));
  await user.click(await screen.findByRole('tab', { name: 'General' }));
  await waitFor(() => expect((screen.getByRole('textbox', { name: /^Código interno/ }) as HTMLInputElement).value).toBe(childUnit.code));
  const detailCalls = vi.mocked(api.raw).mock.calls.filter(([path]) => path === `/api/organizationtree/admin/nodes/unit/${childUnit.id}`);
  expect(detailCalls).toHaveLength(1);
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});
