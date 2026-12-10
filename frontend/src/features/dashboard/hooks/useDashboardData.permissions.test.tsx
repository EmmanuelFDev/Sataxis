// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { fetchWorkbenchDashboard, fetchWorkerQueueMetrics } from '../api/dashboardRepository';
import type { WorkerQueueMetrics } from '../domain/types/dashboardApiTypes';
import { useDashboardData } from './useDashboardData';

const auth = vi.hoisted(() => ({ userId: 'usuario-limitado', allowed: false }));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: {
  id: auth.userId, canReadWorkerMetrics: auth.allowed,
} }) }));
vi.mock('@/services/systemTimeZone', () => ({ useSystemTimeZone: () => ({ data: {
  localNow: '2026-11-22T12:00:00', ianaId: 'America/Buenos_Aires',
} }) }));
vi.mock('../api/dashboardRepository', () => ({
  buildDashboardRangeQuery: () => 'range=7d',
  fetchWorkbenchDashboard: vi.fn(() => new Promise<never>(() => {})),
  fetchWorkerQueueMetrics: vi.fn(),
}));

const clients: QueryClient[] = [];
function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  clients.push(client);
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, ...renderHook(() => useDashboardData(), { wrapper }) };
}

beforeEach(() => {
  auth.userId = 'usuario-limitado'; auth.allowed = false;
  vi.clearAllMocks();
  vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
  vi.mocked(fetchWorkerQueueMetrics).mockRejectedValue(new Error('Métricas temporalmente no disponibles'));
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.useRealTimers(); });

it('no consulta métricas sin capacidad, tampoco con refresh manual o sondeo', async () => {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
  const { result } = setup();
  await waitFor(() => expect(fetchWorkbenchDashboard).toHaveBeenCalled());
  act(() => { void result.current.refresh(); });
  await act(async () => { await vi.advanceTimersByTimeAsync(60_001); });
  expect(fetchWorkerQueueMetrics).not.toHaveBeenCalled();
  expect(result.current.workerError).toBeNull();
  expect(result.current.workerDataOutdated).toBe(false);
});

it('mantiene la consulta y el error operativo cuando la API concede la capacidad', async () => {
  auth.allowed = true;
  const { result } = setup();
  await waitFor(() => expect(result.current.workerError).toBe('Métricas temporalmente no disponibles'));
  expect(fetchWorkerQueueMetrics).toHaveBeenCalledTimes(1);
});

it('oculta un error tardío después de retirar la capacidad y no vuelve a consultar', async () => {
  auth.allowed = true;
  let rejectRequest: (reason: Error) => void = () => {};
  vi.mocked(fetchWorkerQueueMetrics).mockReturnValue(new Promise<WorkerQueueMetrics>((_resolve, reject) => { rejectRequest = reject; }));
  const { result, rerender } = setup();
  await waitFor(() => expect(fetchWorkerQueueMetrics).toHaveBeenCalledTimes(1));
  auth.allowed = false;
  rerender();
  await act(async () => { rejectRequest(new Error('Error de la sesión anterior')); });
  expect(result.current.workerError).toBeNull();
  expect(result.current.workerDataOutdated).toBe(false);
  act(() => { void result.current.refresh(); });
  expect(fetchWorkerQueueMetrics).toHaveBeenCalledTimes(1);
});

it('aísla la caché por Usuario y por capacidad', () => {
  const first = DOMAIN_QUERIES.dashboard.keys.workerMetrics('primero', true);
  expect(first).not.toEqual(DOMAIN_QUERIES.dashboard.keys.workerMetrics('segundo', true));
  expect(first).not.toEqual(DOMAIN_QUERIES.dashboard.keys.workerMetrics('primero', false));
});
