// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import * as repository from '../api/scheduledJobsRepository';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import { useScheduledQueueControl } from './useScheduledQueueControl';
import { useScheduledQueueQuery } from './useScheduledQueueQuery';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  return ({ children }: PropsWithChildren) => <RememberedViewStateScope><QueryClientProvider client={client}>{children}</QueryClientProvider></RememberedViewStateScope>;
}

const item = (id: string, name: string): ScheduledQueueItem => ({
  id, name, module: 'Report', scheduleType: 'Manual', isEnabled: true, nextRunAt: null, lastRunAt: null,
  lastResultMessage: '', status: 'Idle', queueState: 'En espera', canCancel: false, canPause: true, canRunNow: true,
  source: 'ScheduledJob', deletionPending: false, governedOperations: [],
});

it('conserva las filas y el total del servidor y envía página, búsqueda, estado y orden', async () => {
  const rows = [item('11111111-1111-4111-8111-111111111111', 'Zeta'), item('22222222-2222-4222-8222-222222222222', 'Alfa')];
  const load = vi.spyOn(repository, 'fetchScheduledQueue').mockImplementation(async query => ({
    total: 250, page: query.page, pageSize: query.pageSize, items: rows, paused: false,
  }));
  const { result } = renderHook(() => useScheduledQueueQuery({ initialPageSize: 100 }), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.total).toBe(250));
  expect(result.current.pagedItems).toEqual(rows);
  act(() => result.current.changePage(2, 100));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(
    expect.objectContaining({ page: 2, pageSize: 100 }), expect.any(AbortSignal),
  ));
  act(() => result.current.setSearch('Campaña'));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(
    expect.objectContaining({ page: 1, search: 'Campaña' }), expect.any(AbortSignal),
  ));
  act(() => result.current.setFilter('running'));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(
    expect.objectContaining({ page: 1, filter: 'running' }), expect.any(AbortSignal),
  ));
  act(() => result.current.changeSort('name'));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(
    expect.objectContaining({ sortBy: 'name', sortDir: 'desc' }), expect.any(AbortSignal),
  ));
  expect(result.current.pagedItems).toEqual(rows);
});

it('cancela la lectura anterior al buscar y la vigente al desmontar', async () => {
  const load = vi.spyOn(repository, 'fetchScheduledQueue').mockImplementation(() => new Promise(() => {}));
  const { result, unmount } = renderHook(() => useScheduledQueueQuery(), { wrapper: wrapper() });
  await waitFor(() => expect(load).toHaveBeenCalledTimes(1));
  const firstSignal = load.mock.calls[0][1];
  expect(firstSignal).toBeInstanceOf(AbortSignal);
  expect(firstSignal?.aborted).toBe(false);
  act(() => result.current.setSearch('Otra campaña'));
  await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
  expect(firstSignal?.aborted).toBe(true);
  const currentSignal = load.mock.calls[1][1];
  expect(currentSignal).toBeInstanceOf(AbortSignal);
  expect(currentSignal).not.toBe(firstSignal);
  expect(currentSignal?.aborted).toBe(false);
  unmount();
  expect(currentSignal?.aborted).toBe(true);
});

it('lee sólo el estado ligero para el control de pausa', async () => {
  const full = vi.spyOn(repository, 'fetchScheduledQueue');
  const state = vi.spyOn(repository, 'fetchScheduledQueueState').mockResolvedValue({ paused: true });
  const { result } = renderHook(() => useScheduledQueueControl(), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isPaused).toBe(true));
  expect(state).toHaveBeenCalledTimes(1);
  expect(full).not.toHaveBeenCalled();
});
