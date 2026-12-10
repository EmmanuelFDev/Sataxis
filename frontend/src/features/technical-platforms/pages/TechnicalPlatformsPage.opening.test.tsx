// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SidebarProvider } from '@/components/ui/sidebar';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { BreadcrumbActionsProvider } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import * as repository from '../api/technicalPlatformsRepository';
import { TechnicalPlatformsPage } from './TechnicalPlatformsPage';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }), useResourcePermission: () => true }));
const item: TechnicalPlatform = { id: '11111111-1111-4111-8111-111111111111', code: 'PLAT', name: 'Plataforma actual',
  description: 'Original', type: 'Database', criticality: 'Medium', environment: 'Development', status: 'Active',
  technicalOwnerPersonId: null, functionalOwnerPersonId: null, securityOwnerPersonId: null,
  createdAt: '', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
  isDeleted: false, deletionPending: false, deletionTaskId: null, rowVersion: 'original', governedOperations: [] };

beforeEach(() => {
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it.each(['view', 'edit'] as const)('abre directamente en %s con una lectura y conserva la base al editar', async mode => {
  vi.spyOn(repository, 'listTechnicalPlatforms').mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 20 });
  let finish!: (value: TechnicalPlatform) => void;
  const read = vi.spyOn(repository, 'getTechnicalPlatform').mockImplementationOnce(() => new Promise(resolve => { finish = resolve; }))
    .mockResolvedValue({ ...item, name: 'Remoto posterior', rowVersion: 'posterior' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(DOMAIN_QUERIES.technicalPlatforms.keys.item(item.id), { ...item, name: 'Caché anterior' });
  const router = createMemoryRouter([{ path: '/plataformas', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider>
      <TechnicalPlatformsPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: [{ pathname: '/plataformas', state: { technicalPlatformId: item.id, mode } }] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await waitFor(() => expect(read).toHaveBeenCalledTimes(1));
  expect(screen.queryByRole('textbox', { name: /^Nombre/ })).toBeNull();
  await act(async () => finish(item));
  const name = await screen.findByRole('textbox', { name: /^Nombre/ }) as HTMLInputElement;
  expect(name.value).toBe(item.name);
  if (mode === 'view') await user.click(screen.getByRole('button', { name: /^Editar/ }));
  await waitFor(() => expect(name.disabled).toBe(false));
  expect(read).toHaveBeenCalledTimes(1);
  fireEvent.change(name, { target: { value: 'Borrador' } });
  await act(async () => client.invalidateQueries({ queryKey: DOMAIN_QUERIES.technicalPlatforms.keys.item(item.id) }));
  expect(name.value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(name.value).toBe('Borrador');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(name.value).toBe('Remoto posterior'));
  await user.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Cerrar detalle' })).toBeNull());
  await waitFor(() => expect(router.state.location.state?.technicalPlatformId ?? null).toBeNull());
  await user.click(screen.getByText('PLAT', { exact: true }));
  await waitFor(() => expect(router.state.location.state?.technicalPlatformId).toBe(item.id));
  await screen.findByRole('textbox', { name: /^Nombre/ }, { timeout: 15_000 });
  expect(read).toHaveBeenCalledTimes(3);
  await act(async () => client.clear());
}, 30_000);
