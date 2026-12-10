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
import * as repository from '../api/positionsRepository';
import { PositionsPage } from './PositionsPage';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

const positionAccess = vi.hoisted(() => ({ read: true, updateAttributes: true }));

vi.mock('../domain/positionPermissions', () => ({
  usePositionPermissions: () => ({
    read: positionAccess.read, create: true, delete: true, updateAttributes: positionAccess.updateAttributes, activate: true, edit: true,
    deactivate: true, addLaborRole: true, removeLaborRole: true,
  }),
}));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, isLoading: false, error: null,
    requiredApprovalCount: 1, operationReasonMode: 'Required', operationReasonRequiredByApproval: true }),
}));
function HeaderActions() { return <>{useBreadcrumbActions()?.actions}</>; }
beforeEach(() => {
  positionAccess.read = true;
  positionAccess.updateAttributes = true;
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

it('no consulta el catálogo al abrir directamente la ruta sin permiso de lectura', () => {
  positionAccess.read = false;
  const list = vi.spyOn(repository, 'listPositions');
  render(<PositionsPage />);
  expect(screen.getByRole('status').textContent).toContain('No tenés permiso');
  expect(list).not.toHaveBeenCalled();
});

it('inicia Motivo vacío, lo exige y conserva ante rechazo del descarte', async () => {
  vi.spyOn(repository, 'listPositions').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
  const preview = vi.spyOn(repository, 'previewPositionApprovals').mockResolvedValue({ flows: [{
    operation: 'Alta', policy: 'Alta de Posición', configuredLevelCount: 1, requiredDecisionCount: 1,
    allowMultipleFunctions: false, issue: null,
    assignees: [{ level: 1, label: 'Responsable de la Posición', username: 'avera', personName: 'Ana Vera', group: null }],
  }] });
  const create = vi.spyOn(repository, 'createPositionLaborRoleModel').mockResolvedValue({
    id: '11111111-1111-4111-8111-111111111111', code: 'POS', name: 'Posición', description: '', criticality: 'Medium',
    status: 'Pending', deletionPending: false, deletionTaskId: null, governedOperations: [], rowVersion: 'version',
    laborRoles: [], impactedPeople: 0, pendingChanges: 0, relationshipGovernedOperations: [],
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/posiciones', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider><HeaderActions />
      <PositionsPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/posiciones'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await user.click(await screen.findByRole('button', { name: /Crear posición/i }));
  fireEvent.change(await screen.findByRole('textbox', { name: /^Nombre/ }), { target: { value: 'Posición' } });
  fireEvent.change(screen.getByRole('textbox', { name: /^Código/ }), { target: { value: 'POS' } });
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  let confirmation = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  expect(preview).toHaveBeenCalledWith(expect.objectContaining({ code: 'POS', name: 'Posición' }));
  expect(within(confirmation).getByText('Requiere aprobación: avera (Ana Vera)')).toBeTruthy();
  const reason = within(confirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement;
  expect(reason.value).toBe('');
  expect(within(confirmation).getByRole('button', { name: 'Crear' }).hasAttribute('disabled')).toBe(true);
  expect(create).not.toHaveBeenCalled();
  fireEvent.change(reason, { target: { value: 'Alta solicitada por el área' } });
  await user.click(within(confirmation).getByRole('button', { name: 'Volver' }));
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await user.click(screen.getByRole('button', { name: 'Crear' }));
  confirmation = await screen.findByRole('dialog', { name: 'Confirmar alta' });
  expect((within(confirmation).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Alta solicitada por el área');
  await user.click(within(confirmation).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({ operationReason: 'Alta solicitada por el área' }), expect.anything()));
  client.clear();
});

it('conserva el borrador de Posición al refrescar y revocar el permiso de sus cambios', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const previous = { id, code: 'POS', name: 'Posición', description: 'Descripción anterior', criticality: 'Medium',
    status: 'Active', deletionPending: false, deletionTaskId: null, governedOperations: [], rowVersion: 'version-anterior',
    laborRoles: [], impactedPeople: 0, pendingChanges: 0, relationshipGovernedOperations: [] };
  const current = { ...previous, description: 'Descripción actual', rowVersion: 'version-actual',
    laborRoles: [{ id: '22222222-2222-4222-8222-222222222222', code: 'ROL', name: 'Rol actual' }] };
  vi.spyOn(repository, 'listPositions').mockResolvedValue({ items: [current], total: 1, page: 1, pageSize: 10 });
  const save = vi.spyOn(repository, 'updatePositionLaborRoleModel');
  let resolveDetail!: (value: typeof current) => void;
  vi.spyOn(repository, 'getPositionLaborRoleModel').mockImplementation(() => new Promise(resolve => { resolveDetail = resolve; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(DOMAIN_QUERIES.positions.keys.item(id), previous);
  const router = createMemoryRouter([{ path: '/posiciones', element:
    <UnsavedChangesNavigationProvider><SidebarProvider><BreadcrumbActionsProvider><HeaderActions />
      <PositionsPage /><SataxisDialogHost />
    </BreadcrumbActionsProvider></SidebarProvider></UnsavedChangesNavigationProvider>,
  }], { initialEntries: ['/posiciones'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  await screen.findByText('Posición');
  await user.click(screen.getByTitle('Acciones'));
  await user.click(await screen.findByText('Editar'));
  await waitFor(() => expect(resolveDetail).toBeTypeOf('function'));
  expect(screen.queryByRole('textbox', { name: /^Descripción/ })).toBeNull();
  await act(async () => resolveDetail(current));
  const description = await screen.findByRole('textbox', { name: /^Descripción/ }) as HTMLTextAreaElement;
  expect(description.value).toBe('Descripción actual');
  fireEvent.change(description, { target: { value: 'Borrador de Posición' } });
  positionAccess.updateAttributes = false;
  act(() => { client.setQueryData(DOMAIN_QUERIES.positions.keys.item(id), { ...current,
    description: 'Refresco posterior', rowVersion: 'version-posterior', laborRoles: [] }); });
  expect((screen.getByRole('textbox', { name: /^Descripción/ }) as HTMLTextAreaElement).value).toBe('Borrador de Posición');
  expect(await screen.findByText(/Ya no tenés permiso para guardar/)).toBeTruthy();
  expect(screen.getByRole('textbox', { name: /^Descripción/ })).toHaveProperty('disabled', true);
  expect(screen.queryByRole('button', { name: /^Guardar/ })).toBeNull();
  const editForm = description.closest('form');
  if (editForm) fireEvent.submit(editForm);
  expect(save).not.toHaveBeenCalled();
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect((screen.getByRole('textbox', { name: /^Descripción/ }) as HTMLTextAreaElement).value).toBe('Borrador de Posición');
  await act(async () => { client.clear(); });
});
