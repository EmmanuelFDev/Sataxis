// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useAccessChangeTaskActions } from './useAccessChangeTaskActions';
import { mapAccessChangeTask } from '../domain/accessChangeTask.mapper';
import { useAccessRemediationTaskActions } from './useAccessRemediationTaskActions';
import { mapAccessRemediationTask } from '../domain/accessRemediationTask.mapper';

const { notifyError } = vi.hoisted(() => ({ notifyError: vi.fn() }));
vi.mock('@/shared/hooks/useToastNotification', () => ({
  useToastNotification: () => ({ notifySuccess: vi.fn(), notifyError }),
}));
afterEach(() => { cleanup(); vi.restoreAllMocks(); notifyError.mockClear(); });

it('reintenta la aplicación con la versión vista y mantiene separado el despacho histórico', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue({});
  const id = '11111111-1111-4111-8111-111111111111';
  const post = vi.spyOn(api, 'post').mockResolvedValue({ id, executor: 'Api', applicationStatus: 'Applied' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  const wrapper = ({ children }: PropsWithChildren) => <MemoryRouter>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  </MemoryRouter>;
  const { result } = renderHook(() => useAccessChangeTaskActions(), { wrapper });
  const direct = mapAccessChangeTask({ id, executor: 'Api', applicationStatus: 'Failed', applicationRowVersion: 'versión' });
  await act(async () => { await result.current.retryDispatchTask(direct, 'Revisado'); });
  expect(post).toHaveBeenCalledWith(`/api/accesschangetasks/${id}/retryapplication`, { rowVersion: 'versión', operationReason: 'Revisado' });
  expect(client.getQueryData(DOMAIN_QUERIES.accessChangeTasks.keys.item(id))).toMatchObject({ applicationStatus: 'Applied' });
  await act(async () => {
    await expect(result.current.retryDispatchTask({ ...direct, applicationRowVersion: undefined }, null)).rejects.toThrow('Actualice la ficha');
  });
  expect(post).toHaveBeenCalledTimes(1);
  post.mockResolvedValue({ id, status: 'Queued' });
  await act(async () => { await result.current.retryDispatchTask(mapAccessChangeTask({ id }), null); });
  expect(post).toHaveBeenLastCalledWith(`/api/accesschangetasks/${id}/retrydispatch`, { operationReason: null });
  client.clear();
});

it.each([
  ['modelo', 'aprobar'], ['modelo', 'rechazar'],
  ['acceso', 'aprobar'], ['acceso', 'rechazar'],
] as const)('refresca las tareas después de fallar %s/%s y conserva el borrador', async (family, operation) => {
  vi.spyOn(api, 'raw').mockResolvedValue({});
  const post = vi.spyOn(api, 'post').mockRejectedValue(new Error('La aprobación cambió en otra sesión.'));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity }, mutations: { retry: false } } });
  const keys = [DOMAIN_QUERIES.accessChangeTasks.keys.domain,
    DOMAIN_QUERIES.accessRemediationTasks.keys.domain, DOMAIN_QUERIES.executionQueue.keys.domain];
  for (const key of keys) client.setQueryData(key, ['Dato anterior']);
  const wrapper = ({ children }: PropsWithChildren) => <MemoryRouter>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  </MemoryRouter>;
  const { result } = renderHook(() => ({ model: useAccessChangeTaskActions(), access: useAccessRemediationTaskActions() }), { wrapper });
  if (family === 'modelo') {
    await act(async () => {
      const request = operation === 'aprobar'
        ? result.current.model.approveTask('tarea', 'Comentario conservado', 'flujo-original', 1)
        : result.current.model.rejectTask('tarea', 'Comentario conservado', 'flujo-original', 1);
      await expect(request).rejects.toThrow('La aprobación cambió en otra sesión.');
    });
  } else {
    const task = mapAccessRemediationTask({ id: 'tarea', status: 'PendingApproval',
      justification: 'Motivo de la operación', requiredApprovalCount: 1, approvalCount: 0 });
    await act(async () => { await result.current.access.openAction(operation === 'aprobar' ? 'approve' : 'reject', task); });
    act(() => result.current.access.updateActionForm({ comment: 'Comentario conservado' }));
    await act(async () => { await result.current.access.submitAction(); });
    expect(result.current.access.actionDialog?.task.id).toBe('tarea');
    expect(result.current.access.actionForm.comment).toBe('Comentario conservado');
  }
  expect(post).toHaveBeenCalledTimes(1);
  expect(notifyError).toHaveBeenCalledWith('La aprobación cambió en otra sesión.');
  for (const key of keys) expect(client.getQueryState(key)?.isInvalidated).toBe(true);
  client.clear();
});

it.each(['reject', 'reopen'] as const)('actualiza los desvíos al completar %s una remediación', async (action) => {
  vi.spyOn(api, 'raw').mockResolvedValue({});
  const post = vi.spyOn(api, 'post').mockResolvedValue({});
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  const key = DOMAIN_QUERIES.accessDeviations.keys.domain;
  client.setQueryData(key, ['Dato anterior']);
  const wrapper = ({ children }: PropsWithChildren) => <MemoryRouter>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  </MemoryRouter>;
  const { result } = renderHook(() => useAccessRemediationTaskActions(), { wrapper });
  const task = mapAccessRemediationTask({ id: 'tarea', status: action === 'reject' ? 'PendingApproval' : 'Rejected',
    justification: 'Motivo de la operación', requiredApprovalCount: 1, approvalCount: 0 });
  await act(async () => { await result.current.openAction(action, task); });
  act(() => result.current.updateActionForm({ comment: 'Motivo de prueba' }));
  await act(async () => { await result.current.submitAction(); });

  expect(post).toHaveBeenCalledTimes(1);
  expect(client.getQueryState(key)?.isInvalidated).toBe(true);
  client.clear();
});
