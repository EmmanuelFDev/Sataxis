// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import type { AgileAssignedPeopleTablePage, AgileAssignedPeopleTableParameters } from '../domain/agileAssignedPeopleTable.types';
import { useAgileAssignedPeopleLiveQuery } from './useAgileAssignedPeopleLiveQuery';

const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.forEach(client => client.clear()); clients.length = 0; vi.restoreAllMocks(); });
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } }); clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
function response(request: AgileAssignedPeopleTableParameters): AgileAssignedPeopleTablePage {
  return { items: [], total: 5001, page: request.page, pageSize: request.pageSize,
    counts: { current: 5001, scheduled: 1000, history: 1000, total: 7001 }, nextValidityBoundary: null };
}

it('agrega páginas de la pestaña activa y reinicia el scroll al buscar o cambiar ámbito', async () => {
  const load = vi.fn(async (request: AgileAssignedPeopleTableParameters, _signal?: AbortSignal) => response(request));
  const { result, rerender } = renderHook(({ search, scope }) => useAgileAssignedPeopleLiveQuery(['asignaciones', scope], load, true, search),
    { initialProps: { search: '', scope: 'uno' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.total).toBe(5001));
  expect(load).toHaveBeenCalledOnce(); expect(result.current.counts?.total).toBe(7001);
  await act(async () => { await result.current.fetchNextPage(); });
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2, pageSize: 100 }), expect.any(AbortSignal)));
  act(() => result.current.changeBucket('history'));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1, bucket: 'history' }), expect.any(AbortSignal)));
  await act(async () => { await result.current.fetchNextPage(); });
  rerender({ search: 'Ana', scope: 'uno' });
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1, search: 'Ana', bucket: 'history' }), expect.any(AbortSignal)));
  await act(async () => { await result.current.fetchNextPage(); });
  rerender({ search: 'Ana', scope: 'dos' });
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1, search: 'Ana' }), expect.any(AbortSignal)));
});

it('refresca al vencer una fila fuera de la página visible', async () => {
  const boundary = new Date(Date.now() + 250).toISOString();
  const load = vi.fn(async (request: AgileAssignedPeopleTableParameters) => ({ ...response(request),
    nextValidityBoundary: load.mock.calls.length === 1 ? boundary : null }));
  const { result } = renderHook(() => useAgileAssignedPeopleLiveQuery(['asignaciones-limite'], load, true), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isSuccess).toBe(true));
  expect(result.current.items).toEqual([]);
  await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
});

it('cancela la siguiente página al cambiar de pestaña y conserva el tamaño remoto', async () => {
  const signals: AbortSignal[] = [];
  const load = vi.fn(async (request: AgileAssignedPeopleTableParameters, signal?: AbortSignal) => {
    if (signal) signals.push(signal);
    if (request.page === 2) await new Promise<void>((_resolve, reject) => {
      signal?.addEventListener('abort', () => reject(new DOMException('Consulta cancelada', 'AbortError')), { once: true });
    });
    return response(request);
  });
  const { result } = renderHook(() => useAgileAssignedPeopleLiveQuery(['asignaciones-cancelacion'], load, true), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isSuccess).toBe(true));
  act(() => { void result.current.fetchNextPage(); });
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }), expect.any(AbortSignal)));
  const previous = signals[signals.length - 1];
  act(() => result.current.changeBucket('scheduled'));
  await waitFor(() => expect(previous.aborted).toBe(true));
  expect(load).toHaveBeenLastCalledWith(expect.objectContaining({ page: 1, pageSize: 100, bucket: 'scheduled' }), expect.any(AbortSignal));
});
