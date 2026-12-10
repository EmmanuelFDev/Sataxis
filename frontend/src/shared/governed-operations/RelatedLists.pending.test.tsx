// @vitest-environment jsdom
import { act, cleanup, render, renderHook, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import * as relations from '@/features/organization-unit-positions/api/organizationUnitPositionsRepository';
import * as identities from '@/features/persons/api/relatedIdentityAssignmentsRepository';
import { organizationUnitPositionRelationSchema } from '@/features/organization-unit-positions/api/organizationUnitPositionSchemas';
import { relatedIdentityAssignmentSchema } from '@/features/persons/api/relatedIdentityAssignmentSchemas';
import { useOrganizationUnitPositionRelationsInfiniteQuery } from '@/features/organization-unit-positions/hooks/useOrganizationUnitPositionRelationsInfiniteQuery';
import { useRelatedIdentitiesInfiniteQuery } from '@/features/persons/hooks/useRelatedIdentitiesInfiniteQuery';
import type { EntityId } from '@/shared/entityId';
import { governedOperationSummarySchema } from './governedOperationSchema';
import { isGovernedOperationQuery } from './governedOperationQuery';
import { useRelatedListPendingStates } from './useRelatedListPendingStates';

vi.mock('@/services/displayTimeZone', () => ({ useDisplayTimeZone: () => 'America/Argentina/Buenos_Aires' }));
const id = '11111111-1111-4111-8111-111111111111' as EntityId;
const targetId = '22222222-2222-4222-8222-222222222222';
const task = governedOperationSummarySchema.parse({ taskId: '33333333-3333-4333-8333-333333333333', entityType: 'PersonOrganizationalAssignment',
  operationType: 'Move', actionLabel: 'Traslado', elementTypeLabel: 'Posición principal', status: 'Paused',
  presentationState: 'PendingApproval', jobType: 'FormalOrganizationLifecycle', summary: '', blocksEntityOperations: false,
  requestedAt: '2026-11-04T04:00:00Z', availableAt: '2026-11-04T04:00:00Z', isPending: true, isTerminal: false,
  applied: false, effectiveState: 'Pending', childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
const state = { entityId: id, isDeleted: false, governedOperations: [], pendingOperations: [task] };
const relation = organizationUnitPositionRelationSchema.parse({ id, organizationUnitId: targetId, positionId: targetId,
  position: { id: targetId, code: 'POS', name: 'Posición', positionLaborRoles: [] },
  organizationUnit: { id: targetId, code: 'UN', name: 'Unidad' }, laborRoleAssignments: [] });
const assignment = relatedIdentityAssignmentSchema.parse({ id, personId: targetId, organizationUnitPositionId: id,
  isPrimary: true, validFrom: '2026-01-01T00:00:00Z', validTo: null, assignmentSource: 'Prueba',
  person: { id: targetId, employeeNumber: 'TEST', firstName: 'Ana', lastName: 'Prueba', email: 'ana@example.test' },
  organizationUnitPosition: { ...relation } });

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: React.ReactNode }) => <MemoryRouter><QueryClientProvider client={client}>{children}</QueryClientProvider></MemoryRouter>;
  return { client, wrapper };
}
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each(['organizationUnit', 'position'] as const)('la pestaña consulta por lote el vínculo exacto, no la Unidad ni la Posición (%s)', async kind => {
  const { client, wrapper } = setup();
  const rows = vi.spyOn(relations, 'listOrganizationUnitPositionRelations').mockResolvedValue({ items: [relation], total: 1, page: 1, pageSize: 20 });
  const load = vi.spyOn(api, 'raw').mockResolvedValue([state]);
  const test = renderHook(() => useOrganizationUnitPositionRelationsInfiniteQuery({ kind, id }, ''), { wrapper });
  await waitFor(() => expect(test.result.current.items[0]?.statusIndicator).toBeTruthy());
  expect(load).toHaveBeenCalledTimes(1);
  expect(load.mock.calls[0][0]).toBe('/api/governedoperations/OrganizationUnitPosition/states');
  expect(JSON.parse(String(load.mock.calls[0][1]?.body))).toEqual({ ids: [id] });
  render(<MemoryRouter>{test.result.current.items[0].statusIndicator}</MemoryRouter>);
  expect(screen.getByRole('link', { name: /Traslado de posición/ }).getAttribute('data-operation-trigger')).toBe(task.taskId);
  load.mockResolvedValue([]);
  await act(async () => { await client.invalidateQueries({ predicate: isGovernedOperationQuery }); });
  await waitFor(() => expect(test.result.current.items[0].statusIndicator).toBeUndefined());
  expect(test.result.current.items[0].id).toBe(id); expect(test.result.current.total).toBe(1);
  // El cambio de una tarea también refresca el listado: la relación puede aparecer o desaparecer.
  expect(rows).toHaveBeenCalledTimes(2);
  expect(rows.mock.calls.every(([scope]) => scope.kind === kind && scope.id === id)).toBe(true);
});

it.each(['organizationUnit', 'position'] as const)('dos asignaciones de una misma Identidad consultan sus propios IDs (%s)', async kind => {
  const { client, wrapper } = setup();
  const rows = vi.spyOn(identities, 'listRelatedIdentityAssignments').mockResolvedValue({
    items: [assignment, { ...assignment, id: '44444444-4444-4444-8444-444444444444' }], total: 2, page: 1, pageSize: 20 });
  const load = vi.spyOn(api, 'raw').mockResolvedValue([state, { ...state, entityId: '44444444-4444-4444-8444-444444444444' }]);
  const test = renderHook(() => useRelatedIdentitiesInfiniteQuery({ kind, id }, ''), { wrapper });
  await waitFor(() => expect(test.result.current.items[1]?.statusIndicator).toBeTruthy());
  expect(load).toHaveBeenCalledTimes(1);
  expect(load.mock.calls[0][0]).toBe('/api/governedoperations/PersonOrganizationalAssignment/states');
  expect(JSON.parse(String(load.mock.calls[0][1]?.body))).toEqual({ ids: [id, '44444444-4444-4444-8444-444444444444'] });
  load.mockRejectedValue(new Error('No se pudo actualizar las tareas.'));
  await act(async () => { await client.invalidateQueries({ predicate: isGovernedOperationQuery }); });
  await waitFor(() => expect(test.result.current.isError).toBe(true));
  expect(test.result.current.items).toHaveLength(2); expect(test.result.current.items[0].statusIndicator).toBeTruthy();
  load.mockResolvedValue([]);
  await act(async () => { await client.invalidateQueries({ predicate: isGovernedOperationQuery }); });
  await waitFor(() => expect(test.result.current.items[0].statusIndicator).toBeUndefined());
  expect(test.result.current.total).toBe(2); expect(rows).toHaveBeenCalledTimes(1);
});

it.each(['organizationUnit', 'position'] as const)('la lista interna conserva la tarea relacionada cuando termina la propia (%s)', async kind => {
  const { client, wrapper } = setup();
  const own = governedOperationSummarySchema.parse({ ...task, taskId: '55555555-5555-4555-8555-555555555555',
    entityType: 'PersonOrganizationalAssignment', operationType: 'UpdateAttributes', actionLabel: 'Edición', elementTypeLabel: null,
    blocksEntityOperations: true });
  const rows = vi.spyOn(identities, 'listRelatedIdentityAssignments').mockResolvedValue({
    items: [assignment], total: 1, page: 1, pageSize: 20 });
  const load = vi.spyOn(api, 'raw').mockResolvedValue([{ ...state, governedOperations: [own], pendingOperations: [own, task] }]);
  const test = renderHook(() => useRelatedIdentitiesInfiniteQuery({ kind, id }, ''), { wrapper });
  await waitFor(() => expect(test.result.current.items[0]?.statusIndicator).toBeTruthy());
  const cell = render(<MemoryRouter>{test.result.current.items[0].statusIndicator}</MemoryRouter>);
  expect(screen.getByRole('button', { name: '+1 tarea' })).toBeTruthy();

  load.mockResolvedValue([state]);
  await act(async () => { await client.invalidateQueries({ predicate: isGovernedOperationQuery }); });
  await waitFor(() => {
    cell.rerender(<MemoryRouter>{test.result.current.items[0].statusIndicator}</MemoryRouter>);
    expect(screen.getByRole('link', { name: /Traslado de posición/ }).getAttribute('data-operation-trigger')).toBe(task.taskId);
    expect(screen.queryByRole('button', { name: '+1 tarea' })).toBeNull();
  });

  load.mockResolvedValue([{ ...state, pendingOperations: [] }]);
  await act(async () => { await client.invalidateQueries({ predicate: isGovernedOperationQuery }); });
  await waitFor(() => expect(test.result.current.items[0].statusIndicator).toBeUndefined());
  expect(test.result.current.items[0].id).toBe(id);
  expect(test.result.current.total).toBe(1);
  expect(rows).toHaveBeenCalledTimes(1);
});

it('una respuesta tardía de otros IDs no sustituye el resumen del nuevo ámbito', async () => {
  const { wrapper } = setup();
  let resolve!: (value: typeof state[]) => void;
  const previous = new Promise<typeof state[]>(done => { resolve = done; });
  vi.spyOn(api, 'raw').mockReturnValueOnce(previous).mockResolvedValueOnce([{ ...state, entityId: id }]);
  const test = renderHook(({ ids }) => useRelatedListPendingStates('PersonOrganizationalAssignment', ids, true), { wrapper, initialProps: { ids: [targetId] } });
  test.rerender({ ids: [id] });
  await waitFor(() => expect(test.result.current.byId.has(id)).toBe(true));
  await act(async () => { resolve([{ ...state, entityId: targetId }]); await previous; });
  expect(test.result.current.byId.has(id)).toBe(true); expect(test.result.current.byId.has(targetId)).toBe(false);
});

it('cambiar de tipo de entidad no reutiliza metadata aunque coincida el UUID', async () => {
  const { wrapper } = setup();
  let resolve!: (value: typeof state[]) => void;
  const next = new Promise<typeof state[]>(done => { resolve = done; });
  vi.spyOn(api, 'raw').mockResolvedValueOnce([{ ...state, entityId: targetId }]).mockReturnValueOnce(next);
  const test = renderHook(({ entityType }: { entityType: 'PersonOrganizationalAssignment' | 'OrganizationUnitPosition' }) =>
    useRelatedListPendingStates(entityType, [targetId], true), { wrapper, initialProps: { entityType: 'PersonOrganizationalAssignment' } });
  await waitFor(() => expect(test.result.current.byId.has(targetId)).toBe(true));
  test.rerender({ entityType: 'OrganizationUnitPosition' });
  expect(test.result.current.byId.has(targetId)).toBe(false);
  await act(async () => { resolve([{ ...state, entityId: targetId, pendingOperations: [] }]); await next; });
  await waitFor(() => expect(test.result.current.byId.get(targetId)).toEqual([]));
});
