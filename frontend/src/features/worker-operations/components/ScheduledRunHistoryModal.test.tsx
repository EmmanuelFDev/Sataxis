// @vitest-environment jsdom
import { act, cleanup, render, renderHook, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { EntityId } from '@/shared/entityId';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import { GOVERNED_OPERATION_FALLBACK_INTERVAL_MS } from '@/shared/governed-operations/governedOperationFallback';
import * as repository from '../api/scheduledJobsRepository';
import type { ScheduledJobRunHistory } from '../domain/scheduledJob.types';
import { useScheduledRunHistory } from '../hooks/useScheduledRunHistory';
import { ScheduledRunHistoryModal } from './ScheduledRunHistoryModal';

const id = '11111111-1111-4111-8111-111111111111' as EntityId;
const task = governedOperationSummarySchema.parse({ taskId: id, taskKind: 'WorkerTask', entityType: 'ReportRun',
  jobType: 'ReportGeneration', operationType: 'Generate', actionLabel: 'Generación', elementTypeLabel: 'Reporte',
  elementLabel: 'Reporte RPT-001', status: 'Queued', presentationState: 'PendingExecution',
  requestedAt: '2026-11-04T12:00:00Z', availableAt: '2026-11-04T12:00:00Z', isPending: true, isTerminal: false,
  summary: '', applied: false, effectiveState: 'Pending', childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
const history: ScheduledJobRunHistory = { jobId: id, name: 'Proceso de prueba', module: 'Report', status: 'Idle',
  page: 1, pageSize: 20, total: 1, items: [{ id, status: 'Completed', startedAt: '2026-11-04T12:00:00Z',
    finishedAt: '2026-11-04T12:01:00Z', resultMessage: 'RPT-001', detailsJson: '{}', pendingOperations: [task] }] };

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); vi.useRealTimers(); });

it('el historial real muestra estado, resultado y la tarea nativa con su navegación propia', async () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({ matches: false, media: query, onchange: null,
    addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}, dispatchEvent: () => false })));
  vi.spyOn(repository, 'fetchScheduledJobRuns').mockResolvedValue(history);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MemoryRouter><QueryClientProvider client={client}>
    <ScheduledRunHistoryModal jobId={id} open onClose={() => {}} />
  </QueryClientProvider></MemoryRouter>);
  const link = await screen.findByRole('link', { name: /^Reporte - Generación - Pendiente de ejecución/ });
  expect(link.getAttribute('href')).toBe('/worker-operations');
  expect(link.getAttribute('data-operation-trigger')).toBe(task.taskId);
  expect(screen.getByText('RPT-001')).toBeTruthy();
  expect(screen.getByText('Completado')).toBeTruthy();
  expect(screen.getByRole('columnheader', { name: 'Tareas pendientes' })).toBeTruthy();
});

it('cerrar pausa consultas y reabrir actualiza caché fresca conservando página y orden', async () => {
  const load = vi.spyOn(repository, 'fetchScheduledJobRuns').mockImplementation(async (_id, page, pageSize) =>
    ({ ...history, page, pageSize, total: 50 }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: React.ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const test = renderHook(({ open }) => useScheduledRunHistory(id, open), { wrapper, initialProps: { open: false } });
  expect(load).not.toHaveBeenCalled();
  test.rerender({ open: true }); await waitFor(() => expect(test.result.current.total).toBe(50));
  act(() => test.result.current.changeSort({ field: 'result', direction: 'asc' }));
  await waitFor(() => expect(load).toHaveBeenLastCalledWith(
    id,
    1,
    20,
    'result',
    'asc',
    expect.any(AbortSignal),
  ));
  act(() => test.result.current.changePage(2, 20));
  await waitFor(() => expect(test.result.current.page).toBe(2));
  test.rerender({ open: false });
  const count = load.mock.calls.length;
  await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.scheduledJobRuns.keys.table });
  expect(load).toHaveBeenCalledTimes(count);
  client.setQueryData([...DOMAIN_QUERIES.scheduledJobRuns.keys.table, id, 2, 20, { field: 'result', direction: 'asc' }],
    { ...history, page: 2, total: 50 });
  test.rerender({ open: true });
  await waitFor(() => expect(load).toHaveBeenCalledTimes(count + 1));
  expect(test.result.current.page).toBe(2);
  expect(test.result.current.sort).toEqual({ field: 'result', direction: 'asc' });
});

it('cancela la lectura del historial al cambiar de proceso y al desmontar', async () => {
  const load = vi.spyOn(repository, 'fetchScheduledJobRuns').mockImplementation(() => new Promise(() => {}));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const wrapper = ({ children }: { children: React.ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const test = renderHook(({ jobId }) => useScheduledRunHistory(jobId), { wrapper, initialProps: { jobId: id } });
  await waitFor(() => expect(load).toHaveBeenCalledTimes(1));
  const firstSignal = load.mock.calls[0][5];
  expect(firstSignal).toBeInstanceOf(AbortSignal);
  expect(firstSignal?.aborted).toBe(false);
  test.rerender({ jobId: '22222222-2222-4222-8222-222222222222' as EntityId });
  await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
  expect(firstSignal?.aborted).toBe(true);
  const currentSignal = load.mock.calls[1][5];
  expect(currentSignal).toBeInstanceOf(AbortSignal);
  expect(currentSignal).not.toBe(firstSignal);
  expect(currentSignal?.aborted).toBe(false);
  test.unmount();
  expect(currentSignal?.aborted).toBe(true);
});

it('el refresco de respaldo continúa con hijos activos y se detiene al resolverlos', async () => {
  vi.useFakeTimers();
  const derived = { ...task, status: 'Completed', isPending: false, isTerminal: true, presentationState: 'DerivedWorkRunning',
    childSummary: { ...task.childSummary, total: 1, active: 1 } };
  const load = vi.spyOn(repository, 'fetchScheduledJobRuns').mockResolvedValueOnce({ ...history,
    items: [{ ...history.items[0], pendingOperations: [derived] }] }).mockResolvedValue({ ...history,
    items: [{ ...history.items[0], pendingOperations: [] }] });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: React.ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const test = renderHook(() => useScheduledRunHistory(id), { wrapper });
  await act(async () => { await vi.advanceTimersByTimeAsync(1); });
  expect(test.result.current.items).toHaveLength(1);
  await act(async () => { await vi.advanceTimersByTimeAsync(GOVERNED_OPERATION_FALLBACK_INTERVAL_MS + 10); });
  expect(load).toHaveBeenCalledTimes(2);
  await act(async () => { await vi.advanceTimersByTimeAsync(GOVERNED_OPERATION_FALLBACK_INTERVAL_MS * 2); });
  expect(load).toHaveBeenCalledTimes(2);
});

it('un error de actualización conserva historial y pendientes para recuperar la consulta', async () => {
  const load = vi.spyOn(repository, 'fetchScheduledJobRuns').mockResolvedValueOnce(history)
    .mockRejectedValueOnce(new Error('No se pudo actualizar el historial.')).mockResolvedValue(history);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: React.ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const test = renderHook(() => useScheduledRunHistory(id), { wrapper });
  await waitFor(() => expect(test.result.current.items).toHaveLength(1));
  await act(async () => { await test.result.current.query.refetch(); });
  await waitFor(() => expect(test.result.current.error).toBe('No se pudo actualizar el historial.'));
  expect(test.result.current.items[0].pendingOperations).toEqual([task]);
  await act(async () => { await test.result.current.query.refetch(); });
  await waitFor(() => expect(test.result.current.error).toBe(''));
  expect(load).toHaveBeenCalledTimes(3);
});
