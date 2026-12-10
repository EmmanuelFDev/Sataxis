// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { Toaster, toast } from 'sonner';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { BreadcrumbActionsProvider, useBreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';
import { OrganizationUnitTypesPage } from './OrganizationUnitTypesPage';

const grants = vi.hoisted(() => ({ keys: [] as string[] }));
vi.mock('@/features/auth/AuthContext', async (importOriginal) => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => grants.keys.includes(key),
}));

// La política remota no interviene en la protección ni en la navegación probadas.
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', operationReasonMode: 'Optional', operationReasonRequiredByApproval: false, isReady: true, isLoading: false, error: null }),
}));

const item: OrganizationUnitTypeItem = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'AAAAAAABAAA=',
  name: 'Tipo temporal con un nombre largo para verificar que la eliminación gobernada conserve su mensaje completo sin interrumpir el trabajo posterior del usuario', code: 'TEMP', description: 'Descripción original',
  companyId: null, status: 'Active', governedOperations: [],
};
const clients: QueryClient[] = [];

function HeaderActions() {
  return <>{useBreadcrumbActions()?.actions}</>;
}

function setup({ forward = false, initialEdit = false, companyId = null }: { forward?: boolean; initialEdit?: boolean; companyId?: string | null } = {}) {
  let deleted = false;
  const currentItem = { ...item, companyId };
  vi.spyOn(api, 'list').mockImplementation(async () => ({ items: deleted ? [] : [currentItem], total: deleted ? 0 : 1, page: 1, pageSize: 10 }));
  vi.spyOn(api, 'get').mockImplementation(async () => {
    if (deleted) throw new Error('El registro fue eliminado.');
    return currentItem;
  });
  const remove = vi.spyOn(api, 'raw').mockImplementation(async () => {
    deleted = true;
    return { deleted: false, taskId: '22222222-2222-4222-8222-222222222222', workerDispatch: { mode: 'AutomaticAfterApproval', status: 'Queued' } };
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  clients.push(client);
  const catalogEntry = initialEdit
    ? { pathname: '/types', state: { organizationUnitTypeId: item.id, mode: 'edit' } }
    : '/types';
  const router = createMemoryRouter([{ path: '/types', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <Link to="/other">Ir a otra pantalla</Link>
      <HeaderActions /><OrganizationUnitTypesPage /><SataxisDialogHost /><Toaster />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }, { path: '/other', element: <p>Otra pantalla</p> }], {
    initialEntries: forward ? [catalogEntry, '/other'] : ['/other', catalogEntry],
    initialIndex: forward ? 0 : 1,
  });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  return { router, remove };
}

async function openCreate() {
  await act(async () => { fireEvent.click(await screen.findByRole('button', { name: 'Crear tipo de unidad' })); });
  await screen.findByRole('textbox', { name: /^Nombre/ });
}

beforeEach(() => {
  grants.keys = ['Read', 'Create', 'UpdateAttributes', 'Activate', 'Deactivate', 'Delete']
    .map(action => `OrganizationUnitType.${action}`);
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => { cleanup(); toast.dismiss(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('deniega la ruta directa sin consultar el catálogo cuando falta permiso de lectura', () => {
  grants.keys = [];
  setup();
  expect(screen.getByText('No tenés permiso para consultar tipos de unidad.')).toBeTruthy();
  expect(api.list).not.toHaveBeenCalled();
  expect(api.get).not.toHaveBeenCalled();
});

it('una ruta directa de edición con sólo lectura abre una ficha sin edición ni borrado', async () => {
  grants.keys = ['OrganizationUnitType.Read'];
  setup({ initialEdit: true });
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  expect((name as HTMLInputElement).disabled).toBe(true);
  expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Eliminar' })).toBeNull();
});

it('conserva la Empresa al cambiar el nombre de un Tipo de Unidad', async () => {
  const companyId = '33333333-3333-4333-8333-333333333333';
  const { remove: send } = setup({ initialEdit: true, companyId });
  send.mockResolvedValue({ ...item, companyId, name: 'Nombre editado' });
  const user = userEvent.setup();
  const name = await screen.findByRole('textbox', { name: /^Nombre/ });
  await user.clear(name);
  await user.type(name, 'Nombre editado');
  await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  await user.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(send).toHaveBeenCalledOnce());
  const [, request] = send.mock.calls[0];
  const body = JSON.parse((request as { body: string }).body) as { changes: Record<string, unknown> };
  expect(body.changes).toEqual({ name: 'Nombre editado' });
});

it('Cancelar en un alta consulta una sola vez y conserva o descarta el borrador', async () => {
  setup();
  const user = userEvent.setup();
  await openCreate();
  await user.type(screen.getByRole('textbox', { name: /^Nombre/ }), 'Nuevo tipo');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await user.click(screen.getByRole('button', { name: 'Seguir editando' }));
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Nuevo tipo');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  await openCreate();
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('');
});

it('Cancelar en un alta limpia cierra sin confirmar y permite volver a crear', async () => {
  setup();
  await openCreate();
  await userEvent.setup().click(screen.getByRole('button', { name: 'Cancelar' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  await openCreate();
});

it('permite crear inmediatamente después de eliminar desde la ficha, sin recargar', async () => {
  const { router, remove } = setup();
  const user = userEvent.setup();
  await act(async () => { fireEvent.click(await screen.findByText(item.name, { selector: '[title]' })); });
  await screen.findByRole('textbox', { name: /^Nombre/ });
  await user.click(await screen.findByRole('button', { name: 'Eliminar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Eliminar tipo de unidad' });
  await user.click(within(confirmation).getByRole('button', { name: 'Eliminar' }));
  await waitFor(() => expect(remove).toHaveBeenCalledOnce());
  await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
  expect(screen.queryByRole('dialog', { name: 'Operación completada' })).toBeNull();
  expect(await screen.findByText(/Eliminando tipo de unidad/)).toBeTruthy();
  expect(screen.getByText(item.name)).toBeTruthy();
  await openCreate();
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('');
  expect(router.state.location.state?.organizationUnitTypeId ?? null).toBeNull();
});

it.each(['correcto', 'fallido'] as const)('conserva la protección del alta durante el guardado y después de un resultado %s', async outcome => {
  setup();
  let resolveSave!: (created: OrganizationUnitTypeItem) => void;
  let rejectSave!: (error: Error) => void;
  vi.spyOn(api, 'create').mockReturnValue(new Promise<OrganizationUnitTypeItem>((resolve, reject) => {
    resolveSave = resolve;
    rejectSave = reject;
  }));
  const user = userEvent.setup();
  await openCreate();
  await user.type(screen.getByRole('textbox', { name: /^Nombre/ }), 'Nuevo tipo');
  await user.type(screen.getByRole('textbox', { name: /^Código interno/ }), 'NUEVO');
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  await user.click(within(confirmation).getByRole('button', { name: 'Crear' }));
  await screen.findByRole('button', { name: 'Guardando...' });
  expect((screen.getByRole('button', { name: 'Cancelar' }) as HTMLButtonElement).disabled).toBe(true);
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Nuevo tipo');
  if (outcome === 'correcto') {
    await act(async () => { resolveSave({ ...item, name: 'Nuevo tipo', code: 'NUEVO' }); });
    await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
    expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
    expect(screen.queryByRole('dialog', { name: 'Operación completada' })).toBeNull();
    await openCreate();
  } else {
    await act(async () => { rejectSave(new Error('Error de prueba al guardar.')); });
    await user.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
    expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
    await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
    expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Nuevo tipo');
    expect((screen.getByRole('textbox', { name: /^Código interno/ }) as HTMLInputElement).value).toBe('NUEVO');
    await user.click(screen.getByRole('button', { name: 'Cancelar' }));
    await user.click(await screen.findByRole('button', { name: 'Descartar' }));
    await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
  }
});

const pendingExitCases = (['alta', 'edición'] as const).flatMap(mode =>
  (['X', 'Escape', 'exterior', 'enlace', 'Atrás', 'Adelante', 'recarga'] as const)
    .map(exit => ({ mode, exit })));

it.each(pendingExitCases)('bloquea $exit durante el guardado de $mode sin perder datos ni abrir descarte', async ({ mode, exit }) => {
  const initialEdit = mode === 'edición' && exit === 'Adelante';
  const { router } = setup({ forward: exit === 'Adelante', initialEdit });
  let resolveSave!: (saved: OrganizationUnitTypeItem) => void;
  const pending = new Promise<OrganizationUnitTypeItem>(resolve => { resolveSave = resolve; });
  const user = userEvent.setup();
  const draftName = 'Borrador pendiente de respuesta';
  if (mode === 'alta') {
    vi.spyOn(api, 'create').mockReturnValue(pending);
    await openCreate();
    await user.type(screen.getByRole('textbox', { name: /^Código interno/ }), 'PENDING');
  } else {
    vi.spyOn(api, 'raw').mockReturnValue(pending);
    if (!initialEdit) {
      await act(async () => { fireEvent.click(await screen.findByText(item.name, { selector: '[title]' })); });
      await user.click(await screen.findByRole('button', { name: 'Editar (E)' }));
    } else await screen.findByRole('textbox', { name: /^Nombre/ });
  }
  await user.clear(screen.getByRole('textbox', { name: /^Nombre/ }));
  await user.type(screen.getByRole('textbox', { name: /^Nombre/ }), draftName);
  await user.click(screen.getByRole('button', { name: mode === 'alta' ? 'Crear' : 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: mode === 'alta' ? 'Confirmar alta' : 'Confirmar cambios' });
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Cambio pedido por el área' } });
  await user.click(within(confirmation).getByRole('button', { name: mode === 'alta' ? 'Crear' : 'Guardar' }));
  await screen.findByRole('button', { name: 'Guardando...' });
  const saved = { ...item, name: draftName, code: mode === 'alta' ? 'PENDING' : item.code, rowVersion: 'version-confirmada' };
  try {
    if (exit === 'X') await user.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
    else if (exit === 'Escape') {
      screen.getByRole('button', { name: 'Cerrar detalle' }).focus();
      await user.keyboard('{Escape}');
    } else if (exit === 'exterior') {
      const backdrop = screen.getByRole('dialog').previousElementSibling;
      if (!(backdrop instanceof HTMLElement)) throw new Error('No se encontró el fondo del formulario real.');
      await user.click(backdrop);
    } else if (exit === 'enlace') await user.click(screen.getByRole('link', { name: 'Ir a otra pantalla' }));
    else if (exit === 'Atrás' || exit === 'Adelante') {
      await act(async () => { await router.navigate(exit === 'Atrás' ? -1 : 1); });
    } else {
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    }
    expect(router.state.location.pathname).toBe('/types');
    expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe(draftName);
    expect((screen.getByRole('textbox', { name: /^Código interno/ }) as HTMLInputElement).value).toBe(saved.code);
    expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
    expect((screen.getByRole('button', { name: 'Cancelar' }) as HTMLButtonElement).disabled).toBe(true);
  } finally {
    await act(async () => { resolveSave(saved); });
  }
  await waitFor(() => expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull());
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  const afterSave = new Event('beforeunload', { cancelable: true });
  window.dispatchEvent(afterSave);
  expect(afterSave.defaultPrevented).toBe(false);
});
