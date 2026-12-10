// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { accessChangeTasksApi } from '../api/accessChangeTasksApi';
import { accessRemediationTasksApi } from '../api/accessRemediationTasksApi';
import { useAccessChangeTaskDetailQuery } from './useAccessChangeTaskDetailQuery';
import { useAccessRemediationTaskDetailQuery } from './useAccessRemediationTaskDetailQuery';
import { reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import type { GovernedOperationRealtimeChangeKind } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';

const taskId = '11111111-1111-4111-8111-111111111111';
const executionId = '22222222-2222-4222-8222-222222222222';
const observationId = '33333333-3333-4333-8333-333333333333';
const otherId = '44444444-4444-4444-8444-444444444444';
const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, wrapper };
}

it.each<GovernedOperationRealtimeChangeKind>(['OperationalState', 'RowChanged', 'ListComposition'])(
  'el detalle de modelo se actualiza con %s de la entidad afectada', async changeKind => {
    const read = vi.spyOn(accessChangeTasksApi, 'getById')
      .mockResolvedValueOnce({ id: taskId, status: 'Running', entityType: 'Person' })
      .mockResolvedValue({ id: taskId, status: 'Completed', entityType: 'Person' });
    const { client, wrapper } = setup();
    const view = renderHook(() => useAccessChangeTaskDetailQuery(taskId), { wrapper });
    await waitFor(() => expect(view.result.current.task?.status).toBe('Running'));
    await act(async () => { await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
      { operationId: taskId, entityType: 'Person', entityId: otherId, changeKind },
    ] }); });
    await waitFor(() => expect(view.result.current.task?.status).toBe('Completed'));
    expect(read).toHaveBeenCalledTimes(2);
  },
);

it.each([taskId, executionId, observationId])('el detalle de acceso reconoce la tarea, ejecución u observación %s', async operationId => {
  const initial = { id: taskId, status: 'PendingExecution', executionQueueItemId: executionId,
    observation: { executionQueueItemId: observationId, status: 'Queued' } };
  const read = vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValueOnce(initial)
    .mockResolvedValue({ ...initial, status: 'Verified' });
  const { client, wrapper } = setup();
  const view = renderHook(() => useAccessRemediationTaskDetailQuery(taskId), { wrapper });
  await waitFor(() => expect(view.result.current.task?.status).toBe('PendingExecution'));
  await act(async () => { await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
    { operationId, entityType: 'Account', entityId: otherId, changeKind: 'OperationalState' },
  ] }); });
  await waitFor(() => expect(view.result.current.task?.status).toBe('Verified'));
  expect(read).toHaveBeenCalledTimes(2);
});

it('un evento ajeno no vuelve a pedir el detalle abierto', async () => {
  const read = vi.spyOn(accessChangeTasksApi, 'getById').mockResolvedValue({ id: taskId, status: 'Running' });
  const { client, wrapper } = setup();
  const view = renderHook(() => useAccessChangeTaskDetailQuery(taskId), { wrapper });
  await waitFor(() => expect(view.result.current.task?.status).toBe('Running'));
  await act(async () => { await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
    { operationId: otherId, entityType: 'Person', entityId: otherId, changeKind: 'RowChanged' },
  ] }); });
  expect(read).toHaveBeenCalledTimes(1);
});

it('actualiza el detalle mientras hay trabajos derivados activos y se detiene al finalizar', async () => {
  const activeSummary = {
    total: 2, pending: 1, running: 0, paused: 0, completed: 1,
    failed: 0, rejected: 0, cancelled: 0,
  };
  const finishedSummary = {
    ...activeSummary, pending: 0, completed: 2,
  };
  const read = vi.spyOn(accessChangeTasksApi, 'getById')
    .mockResolvedValueOnce({ id: taskId, status: 'Completed', childSummary: activeSummary })
    .mockResolvedValue({ id: taskId, status: 'Completed', childSummary: finishedSummary });
  const { wrapper } = setup();
  const view = renderHook(() => useAccessChangeTaskDetailQuery(taskId), { wrapper });

  await waitFor(() => expect(view.result.current.task?.childSummary?.pending).toBe(1));
  await waitFor(() => expect(view.result.current.task?.childSummary?.completed).toBe(2), { timeout: 3_500 });
  const callsAfterCompletion = read.mock.calls.length;
  await new Promise(resolve => window.setTimeout(resolve, 2_200));

  expect(read).toHaveBeenCalledTimes(callsAfterCompletion);
});
