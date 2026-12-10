// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { PositionEdit } from '@/features/positions/components/PositionEdit';
import { AgileRoleEdit } from '@/features/agile-governance/roles/components/AgileRoleEdit';
import * as positions from '@/features/positions/api/positionsRepository';
import * as roles from '@/features/agile-governance/roles/api/agileRolesRepository';
import { positionDetailDtoSchema } from '@/features/positions/api/positionSchemas';
import { mapPositionDetail } from '@/features/positions/domain/positionMapper';
import type { AgileRoleDetail } from '@/features/agile-governance/roles/domain/agileRole.types';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { governedOperationSummarySchema, type GovernedOperationSummary } from './governedOperationSchema';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useAuth: () => ({ currentSysUser: null }),
  useGrantedResourcePermissions: () => ['AgileRole.Read', 'AgileRole.UpdateAttributes', 'Position.Read', 'Position.UpdateAttributes'],
  useResourcePermission: (key: string) => [
    'Position.Read', 'Position.UpdateAttributes', 'AgileRole.Read', 'AgileRole.UpdateAttributes',
  ].includes(key),
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Immediate', requiredApprovalCount: 0, isReady: true, isLoading: false, error: null,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

const position = mapPositionDetail(positionDetailDtoSchema.parse({ id: '11111111-1111-4111-8111-111111111111',
  code: 'POS', name: 'Posición original', description: 'Descripción original', rowVersion: 'original', pendingOperations: [] }));
const role: AgileRoleDetail = { id: position.id, rowVersion: 'original', code: 'ROL', name: 'Rol original', description: 'Descripción original',
  status: 'Activo', validFrom: null, validTo: null, assignmentCount: 0, technicalRoles: [], technicalPermissions: [],
  governedOperations: [], pendingOperations: [] };
const pending = governedOperationSummarySchema.parse({ taskId: '22222222-2222-4222-8222-222222222222',
  entityType: 'Person', operationType: 'AssignRelation', actionLabel: 'Asignación', elementTypeLabel: 'Identidad', elementLabel: 'Identidad Ana',
  jobType: 'AgilePersonLifecycle', status: 'Paused', presentationState: 'PendingApproval', summary: '',
  requestedAt: '2026-11-04T04:00:00Z', availableAt: '2026-11-04T04:00:00Z', isPending: true, isTerminal: false,
  blocksEntityOperations: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
type Kind = 'position' | 'role';
let remotePosition = position;
let remoteRole = role;
let client: ReturnType<typeof createSataxisQueryClient>;

function Harness({ kind }: { kind: Kind }) {
  const manager = useModalManager('edit', kind === 'position' ? position : role);
  const editor = () => kind === 'position'
    ? <PositionEdit id={position.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} />
    : <AgileRoleEdit id={role.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} />;
  return <><button onClick={() => { void manager.closeModal(); }}>Cerrar ficha</button>
    {manager.isOpen ? <SplitLayout rows={[]} columns={[]} getRowId={row => row.id} manager={manager}
      layoutMode="split" editSlot={editor} /> : <p>Ficha cerrada</p>}<SataxisDialogHost /></>;
}

beforeEach(() => {
  client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  remotePosition = { ...position }; remoteRole = { ...role };
  vi.spyOn(positions, 'getPositionLaborRoleModel').mockImplementation(async () => remotePosition);
  vi.spyOn(roles, 'getAgileRole').mockImplementation(async () => remoteRole);
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query,
    addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn() }));
});
afterEach(() => { cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

async function receive(kind: Kind, related: GovernedOperationSummary[], own: GovernedOperationSummary[] = []) {
  if (kind === 'position') remotePosition = { ...remotePosition, rowVersion: 'posterior', description: 'Descripción remota',
    governedOperations: own, pendingOperations: related };
  else remoteRole = { ...remoteRole, rowVersion: 'posterior', description: 'Descripción remota', governedOperations: own, pendingOperations: related };
  await act(async () => { await client.invalidateQueries({ queryKey: kind === 'position'
    ? DOMAIN_QUERIES.positions.keys.item(position.id) : DOMAIN_QUERIES.agileRoles.keys.item(role.id) }); });
}

it.each<Kind>(['position', 'role'])('la ficha real muestra la tarea relacionada sin perder el borrador ni bloquear su edición (%s)', async kind => {
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind={kind} /></QueryClientProvider></MemoryRouter>);
  const field = await screen.findByDisplayValue('Descripción original');
  fireEvent.change(field, { target: { value: 'Borrador local' } });
  await receive(kind, [pending]);
  expect(screen.queryByRole('link', { name: /Identidad - Asignación/ })).toBeNull();
  fireEvent.click(await screen.findByRole('button', { name: 'Ver 1 alerta relacionada' }));
  await waitFor(() => expect(document.querySelector(`[data-operation-trigger="${pending.taskId}"]`)).not.toBeNull());
  const link = document.querySelector(`[data-operation-trigger="${pending.taskId}"]`) as HTMLAnchorElement;
  expect(link.getAttribute('data-operation-trigger')).toBe(pending.taskId);
  expect((field as HTMLTextAreaElement).value).toBe('Borrador local');
  expect(field.hasAttribute('disabled')).toBe(false);
  await receive(kind, []);
  await waitFor(() => expect(document.querySelector(`[data-operation-trigger="${pending.taskId}"]`)).toBeNull());
  expect((field as HTMLTextAreaElement).value).toBe('Borrador local');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect((field as HTMLTextAreaElement).value).toBe('Borrador local');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
});

it.each<Kind>(['position', 'role'])('el bloqueo propio sigue vigente al mostrar pendientes relacionados (%s)', async kind => {
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind={kind} /></QueryClientProvider></MemoryRouter>);
  const field = await screen.findByDisplayValue('Descripción original');
  const own = { ...pending, taskId: '33333333-3333-4333-8333-333333333333', blocksEntityOperations: true };
  await receive(kind, [own, pending], [own]);
  await waitFor(() => expect(field.hasAttribute('disabled')).toBe(true));
  expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(true);
});

it('guardar después de un refresco usa la versión original y un error conserva el borrador', async () => {
  const save = vi.spyOn(positions, 'updatePositionLaborRoleModel').mockRejectedValue(new Error('La versión cambió.'));
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind="position" /></QueryClientProvider></MemoryRouter>);
  const field = await screen.findByDisplayValue('Descripción original');
  fireEvent.change(field, { target: { value: 'Borrador para guardar' } });
  await receive('position', [pending]);
  fireEvent.click(await screen.findByRole('button', { name: 'Ver 1 alerta relacionada' }));
  await waitFor(() => expect(document.querySelector(`[data-operation-trigger="${pending.taskId}"]`)).not.toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledOnce());
  expect(save.mock.calls[0][1].rowVersion).toBe('original');
  expect(save.mock.calls[0][2].rowVersion).toBe('original');
  expect((field as HTMLTextAreaElement).value).toBe('Borrador para guardar');
});
