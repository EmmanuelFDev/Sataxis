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
import * as repository from '../api/costCentersRepository';
import { CostCentersPage } from './CostCentersPage';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

const readAllowed = vi.hoisted(() => ({ value: true }));
vi.mock('@/features/auth/AuthContext', async (importOriginal) => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => key.startsWith('CostCenter.') && readAllowed.value,
}));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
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
  render(<CostCentersPage />);
  expect(screen.getByText('No tenés permiso para consultar centros de costo.')).toBeTruthy();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('conserva el motivo del alta al rechazar el descarte y lo envía sin texto automático', async () => {
  vi.spyOn(repository, 'listCostCenters').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
  const create = vi.spyOn(repository, 'createCostCenter').mockResolvedValue({
    id: '11111111-1111-4111-8111-111111111111', code: 'COSTO', name: 'Centro nuevo', companyId: null,
    status: 'Active', isDeleted: false, deletionPending: false, deletionTaskId: null, rowVersion: 'version',
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/centros', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <HeaderActions /><CostCentersPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/centros'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await user.click(await screen.findByRole('button', { name: /Crear centro de costo/i }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Nombre/ }), { target: { value: 'Centro nuevo' } });
  fireEvent.change(screen.getByRole('textbox', { name: /^Código interno/ }), { target: { value: 'COSTO' } });
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  let confirmation = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  fireEvent.change(within(confirmation).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Pedido de Finanzas' } });
  await user.click(within(confirmation).getByRole('button', { name: 'Volver' }));
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  confirmation = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  expect((within(confirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Pedido de Finanzas');
  await user.click(within(confirmation).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({ operationReason: 'Pedido de Finanzas' }), expect.anything()));
  await act(async () => { client.clear(); });
});

it('espera la ficha actual antes de editar y conserva el borrador ante un refresco', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const previous = { id, code: 'COSTO', name: 'Nombre anterior', companyId: null, status: 'Inactive',
    isDeleted: false, deletionPending: false, deletionTaskId: null, rowVersion: 'version-anterior' } as const;
  const current = { ...previous, name: 'Nombre actual', status: 'Active' as const, rowVersion: 'version-actual' };
  vi.spyOn(repository, 'listCostCenters').mockResolvedValue({ items: [current], total: 1, page: 1, pageSize: 10 });
  let resolveDetail!: (value: typeof current) => void;
  vi.spyOn(repository, 'getCostCenter').mockImplementation(() => new Promise(resolve => { resolveDetail = resolve; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(DOMAIN_QUERIES.costCenters.keys.item(id), previous);
  const router = createMemoryRouter([{ path: '/centros', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <HeaderActions /><CostCentersPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/centros'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await screen.findByText('Nombre actual');
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Editar'));
  await waitFor(() => expect(resolveDetail).toBeTypeOf('function'));
  expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull();
  await act(async () => resolveDetail(current));
  const name = await screen.findByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe('Nombre actual');
  fireEvent.change(name, { target: { value: 'Borrador de prueba' } });
  act(() => { client.setQueryData(DOMAIN_QUERIES.costCenters.keys.item(id), { ...current, name: 'Refresco posterior', rowVersion: 'version-posterior' }); });
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Borrador de prueba');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect((screen.getByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement).value).toBe('Borrador de prueba');
  await act(async () => { client.clear(); });
});
