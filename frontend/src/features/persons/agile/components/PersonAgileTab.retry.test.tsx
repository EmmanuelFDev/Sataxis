// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { EMPTY_PERSON_FORM } from '../../form/domain/personFormMappers';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { PersonAgileRoleAssignmentItem } from '../domain/personAgileAssignment.types';
import { PersonAgileTab } from './PersonAgileTab';

vi.mock('@/features/access-approval-policy/api/accessApprovalPolicyRepository', () => ({ getAccessApprovalPolicy: async () => ({
  rules: [], actionPolicies: [{ entityType: 'Person', operationType: 'RemoveAgileAssignmentInTribe',
    mode: 'Governed', requiredApprovalCount: 0, operationReasonMode: 'Optional' }],
}) }));
vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({ useGeneralOperationReasonMode: () => 'Optional' }));
vi.mock('@/services/systemTimeZone', async importOriginal => ({
  ...await importOriginal<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => ({ data: { ianaId: 'UTC' } }),
}));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: () => true,
  useGrantedResourcePermissions: () => [
    'AgileTribe.Read',
    ...['Tribe', 'Squad', 'Chapter', 'Guild'].map(kind => `Person.RemoveAgileAssignmentIn${kind}`),
  ],
}));
vi.mock('./PersonAgileAssignmentModal', () => ({ PersonAgileAssignmentModal: () => null }));
vi.mock('./PersonAgilePlanModal', () => ({ PersonAgilePlanModal: () => null }));

const taskId = '22222222-2222-4222-8222-222222222222';
const originalReason = 'Retiro original';
const assignment: PersonAgileRoleAssignmentItem = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'original', personId: '33333333-3333-4333-8333-333333333333',
  personName: 'Persona QA', employeeNumber: 'QA', email: '', positionName: '', organizationUnitName: '',
  structureType: 'Tribe', structureId: '44444444-4444-4444-8444-444444444444', structureName: 'Tribe QA',
  agileRoleId: '55555555-5555-4555-8555-555555555555', agileRoleCode: 'ROL', agileRoleName: 'Rol QA',
  assignmentMode: 'Permanente', status: 'Pendiente de baja', removalRequestedAt: '2026-11-10T10:00:00Z',
  removalReason: originalReason, removalFailure: '', executionQueueItemId: taskId, executionQueueItemStatus: 'Cancelled',
  requiredApprovalCount: 0, governedOperations: [], derivedTechnicalPermissionCount: 0,
  unexpectedTechnicalPermissionCount: 0, soDConflictCount: 0,
};
let client: QueryClient;

beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterEach(() => { cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function view(item: PersonAgileRoleAssignmentItem, canCancelPlans = false, isEditing = true) {
  const raw = vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (path.startsWith('/api/agile/personroleassignments?')) return { items: [item], total: 1 };
    return undefined;
  });
  render(<MemoryRouter><QueryClientProvider client={client}>
    <PersonAgileTab personId={item.personId} formData={EMPTY_PERSON_FORM} setFormData={vi.fn()}
      isEditing={isEditing} canCancelPlans={canCancelPlans} isCreate={false} />
    <SataxisDialogHost />
  </QueryClientProvider></MemoryRouter>);
  return raw;
}

it('permite reintentar el retiro fallido y envía sólo el nuevo Motivo', async () => {
  const ownFailure = governedOperationSummarySchema.parse({ taskId, entityType: 'PersonAgileRoleAssignment',
    operationType: 'RemoveRelation', jobType: 'PersonAgileRoleAssignmentRemoval', status: 'Failed', presentationState: 'RequiresAttention',
    summary: '', requestedAt: '2026-11-10T10:00:00Z', availableAt: '2026-11-10T10:00:00Z',
    isPending: false, isTerminal: true, applied: false, effectiveState: 'Unchanged', blocksEntityOperations: true,
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
  const raw = view({ ...assignment, executionQueueItemStatus: 'Failed', governedOperations: [ownFailure] });
  fireEvent.pointerDown(await screen.findByRole('button', { name: 'Acciones de contexto' }), { button: 0, ctrlKey: false });
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Reintentar retiro' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Reintentar retiro' });
  const input = within(confirmation).getByRole('textbox', { name: /Motivo/ });
  expect((input as HTMLTextAreaElement).value).toBe('');
  expect(raw.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(0);
  fireEvent.change(input, { target: { value: 'Nuevo intento revisado' } });
  fireEvent.click(within(confirmation).getByRole('button', { name: /^Reintentar$/ }));
  await waitFor(() => expect(raw).toHaveBeenCalledWith(`/api/executionqueue/${taskId}/retry`, {
    method: 'POST', body: JSON.stringify({ operationReason: 'Nuevo intento revisado' }),
  }));
  expect(raw.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1);
});

it.each([false, true])('conserva la cancelación futura autorizada al bloquear la edición general (%s)', async canCancelPlans => {
  view({ ...assignment, status: 'Activo', validFrom: '2099-01-01T00:00:00Z', removalRequestedAt: null,
    removalReason: '', executionQueueItemId: null, executionQueueItemStatus: '' }, canCancelPlans, false);
  fireEvent.click(await screen.findByRole('tab', { name: /Programados/ }));
  const button = await screen.findByRole('button', { name: 'Acciones de contexto' });
  if (!canCancelPlans) {
    fireEvent.pointerDown(button, { button: 0, ctrlKey: false });
    expect((await screen.findAllByRole('menuitem', { name: /Ver/ })).length).toBeGreaterThan(0);
    expect(screen.queryByRole('menuitem', { name: 'Cancelar asignación futura' })).toBeNull();
    return;
  }
  fireEvent.pointerDown(button, { button: 0, ctrlKey: false });
  expect(await screen.findByRole('menuitem', { name: 'Cancelar asignación futura' })).toBeTruthy();
  expect(screen.queryByRole('menuitem', { name: 'Remover' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Editar vigencia' })).toBeNull();
});

it('una asignación activa sin vigencia efectiva ofrece el historial de exclusiones en modo consulta', async () => {
  view({ ...assignment, status: 'Activo', effectiveValidity: null, removalRequestedAt: null,
    removalReason: '', executionQueueItemId: null, executionQueueItemStatus: '' });
  fireEvent.click(await screen.findByRole('tab', { name: /Historial/ }));
  const menu = await screen.findByRole('button', { name: 'Acciones de contexto' });
  expect(menu.closest('[aria-disabled="true"]')).toBeNull();
  fireEvent.pointerDown(menu, { button: 0, ctrlKey: false });
  expect(await screen.findByRole('menuitem', { name: 'Historial de exclusiones' })).toBeTruthy();
  expect(screen.getByRole('menuitem', { name: 'Ver Tribe' })).toBeTruthy();
  expect(screen.queryByRole('menuitem', { name: 'Ver Rol Agile' })).toBeNull();
  expect(screen.queryByRole('menuitem', { name: 'Exclusiones' })).toBeNull();
});

it('muestra un retiro cancelado sin ofrecer reintentar ni sustituir una reserva todavía no liberada', async () => {
  view(assignment);
  expect(await screen.findByText('Retiro cancelado')).toBeTruthy();
  fireEvent.pointerDown(screen.getByRole('button', { name: 'Acciones de contexto' }), { button: 0, ctrlKey: false });
  expect((await screen.findByRole('menuitem', { name: 'Remover' })).getAttribute('aria-disabled')).toBe('true');
  expect(screen.queryByRole('menuitem', { name: 'Reintentar retiro' })).toBeNull();
});

it('permite solicitar un retiro nuevo con la versión posterior a la cancelación', async () => {
  const raw = view({ ...assignment, status: 'Activo', rowVersion: 'restaurada', removalRequestedAt: null,
    removalReason: '', executionQueueItemId: null, executionQueueItemStatus: '' });
  fireEvent.pointerDown(await screen.findByRole('button', { name: 'Acciones de contexto' }), { button: 0, ctrlKey: false });
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Remover' }));
  const dialog = await screen.findByRole('dialog');
  fireEvent.change(within(dialog).getByRole('textbox', { name: /Motivo/ }), { target: { value: 'Nuevo retiro' } });
  fireEvent.click(within(dialog).getByRole('button', { name: /Remover|Retirar|Eliminar/ }));
  await waitFor(() => expect(raw).toHaveBeenCalledWith(
    `/api/agile/personroleassignments/${assignment.id}?rowVersion=restaurada&reason=Nuevo+retiro`, { method: 'DELETE' },
  ));
});
