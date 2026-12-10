// @vitest-environment jsdom
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { afterEach, expect, it, vi } from 'vitest';
import { useWorkerOperationDetailQuery } from './useWorkerOperationDetailQuery';
import { useWorkerOperationsRealtime } from './useWorkerOperationsRealtime';
import { WorkerOperationActionsMenu } from '../components/queue/WorkerOperationActionsMenu';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ExecutionQueueItemDto } from '../api/workerOperations.dto';

const channel = vi.hoisted(() => ({ changed: null as ((items: ExecutionQueueItemDto[]) => void) | null }));
vi.mock('@/shared/governed-operations/ExecutionQueueRealtimeProvider', () => ({
  useExecutionQueueRealtimeConnected: () => true,
  useExecutionQueueRealtime: () => (listeners: { executionQueueJobsChanged?: (items: ExecutionQueueItemDto[]) => void }) => {
    channel.changed = listeners.executionQueueJobsChanged ?? null;
    return () => { channel.changed = null; };
  },
}));
const denied = { allowed: false, visible: false, blockReason: '' };
const allowed = { allowed: true, visible: true, blockReason: '' };
const item: ExecutionQueueItemDto = { id: '11111111-1111-4111-8111-111111111111', status: 'Failed', rowVersion: 'AQ==',
  queueName: 'iam-access', jobType: 'AccessRemediationExecution', operationType: 'Grant', operationVersion: 1,
  priority: 'Normal', priorityWeight: 0, payloadJson: '{}', requestSource: '', entityType: 'AccessRemediationTask',
  correlationId: '', availableAt: '2026-10-31T12:00:00Z', lockedByWorkerName: '', attempts: 1, maxAttempts: 3,
  progressPercent: 15, progressCurrent: 0, progressTotal: 1, progressMessage: '', waitingForResource: '', waitingReasonCode: '',
  pauseRequested: false, pauseReason: '', cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: '',
  actionCapabilities: { canPause: denied, canResume: denied, canRetry: allowed, canCancel: denied, canObserve: allowed } };
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each(['recover', 'close', 'done'] as const)('el menú del Worker ofrece sólo la etapa vigente: %s', async stage => {
  render(<WorkerOperationActionsMenu item={{ ...item, actionCapabilities: {
    canPause: denied, canResume: denied, canRetry: denied, canCancel: denied, canObserve: denied,
    canRecoverOperability: stage === 'recover' ? allowed : denied,
    canCloseAdministrative: stage === 'done' ? denied : allowed,
  } }} onRecoverOperability={() => {}} onCloseAdministrative={() => {}} />);
  if (stage === 'done') { expect(screen.queryByTitle('Acciones')).toBeNull(); return; }
  await userEvent.setup().click(screen.getByTitle('Acciones'));
  expect(Boolean(screen.queryByRole('menuitem', { name: 'Permitir nuevos cambios' }))).toBe(stage === 'recover');
  expect(Boolean(screen.queryByRole('menuitem', { name: 'Cerrar seguimiento' }))).toBe(stage === 'close');
});

it('espera la lectura del servidor antes de mostrar una ficha guardada en caché', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  client.setQueryData(DOMAIN_QUERIES.executionQueue.keys.item(item.id), item);
  let resolveFresh: (value: ExecutionQueueItemDto) => void = () => {};
  vi.spyOn(workerOperationsApi, 'getItem').mockReturnValue(new Promise(resolve => { resolveFresh = resolve; }));
  function Detail() {
    const query = useWorkerOperationDetailQuery(item.id);
    return <span>{query.data ? `Intentos: ${query.data.attempts}` : 'Cargando ficha'}</span>;
  }
  render(<QueryClientProvider client={client}><Detail /></QueryClientProvider>);
  expect(screen.queryByText('Intentos: 1')).toBeNull();
  expect(screen.getByText('Cargando ficha')).toBeTruthy();
  await act(async () => resolveFresh({ ...item, attempts: 2 }));
  await screen.findByText('Intentos: 2');
});

it('conserva el menú mientras reconcilia el canal y actualiza las acciones con la respuesta autenticada', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  let resolveRefresh: (value: ExecutionQueueItemDto) => void = () => {};
  const refresh = new Promise<ExecutionQueueItemDto>(resolve => { resolveRefresh = resolve; });
  const getItem = vi.spyOn(workerOperationsApi, 'getItem').mockResolvedValueOnce(item).mockReturnValueOnce(refresh);
  const retry = vi.fn();
  function Detail() {
    const query = useWorkerOperationDetailQuery(item.id);
    useWorkerOperationsRealtime({ selectedItem: query.item });
    return query.item ? <WorkerOperationActionsMenu item={query.item} onRetry={retry} onObserve={() => {}} /> : null;
  }
  render(<QueryClientProvider client={client}><Detail /></QueryClientProvider>);
  const user = userEvent.setup();
  await user.click(await screen.findByTitle('Acciones'));
  await screen.findByRole('menuitem', { name: 'Reintentar' });
  await act(async () => channel.changed?.([{ ...item, actionCapabilities: null, attempts: 2 }]));
  await waitFor(() => expect(getItem).toHaveBeenCalledTimes(2));
  expect(screen.getByRole('menuitem', { name: 'Reintentar' })).toBeTruthy();
  await act(async () => resolveRefresh({ ...item, attempts: 2, actionCapabilities: { ...item.actionCapabilities!, canRetry: denied } }));
  await waitFor(() => expect(screen.queryByRole('menuitem', { name: 'Reintentar' })).toBeNull());
  expect(screen.getByRole('menuitem', { name: 'Consultar sin modificar' })).toBeTruthy();
  expect(retry).not.toHaveBeenCalled();
});

it('conserva el reintento deshabilitado cuando el servidor informa consultas bloqueantes', async () => {
  const retry = vi.fn();
  render(<WorkerOperationActionsMenu item={{ ...item, actionCapabilities: { ...item.actionCapabilities!,
    canRetry: { allowed: false, visible: true, blockReason: 'Resuelva las consultas de la sincronización.' } } }} onRetry={retry} />);
  const user = userEvent.setup();
  await user.click(screen.getByTitle('Acciones'));
  await user.click(screen.getByRole('menuitem', { name: 'Reintentar' }));
  expect(retry).not.toHaveBeenCalled();
});
