// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { CostCenter } from '../domain/costCenterTypes';
import { listCostCenters } from '../api/costCentersRepository';
import { useCostCentersQuery } from './useCostCentersQuery';

vi.mock('../api/costCentersRepository', () => ({
  listCostCenters: vi.fn(),
  loadCostCenterRecords: vi.fn(),
}));

const item: CostCenter = {
  id: '11111111-1111-4111-8111-111111111111',
  code: 'CC-01',
  name: 'Centro de costo',
  companyId: null,
  status: 'Active',
  isDeleted: false,
  deletionPending: false,
  deletionTaskId: null,
  rowVersion: 'AAAAAAAAB9E=',
  governedOperations: [],
};

let client: QueryClient;

function Wrapper({ children }: { children: ReactNode }) {
  return <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}

beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  vi.mocked(listCostCenters).mockResolvedValue({ items: [item], total: 1, page: 1, pageSize: 10 });
});

afterEach(() => {
  cleanup();
  client.clear();
  vi.clearAllMocks();
});

it('conserva las filas sin loader durante una revalidación de SignalR', async () => {
  const { result } = renderHook(() => useCostCentersQuery(), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.loading).toBe(false));

  let resolve!: (value: Awaited<ReturnType<typeof listCostCenters>>) => void;
  const response = new Promise<Awaited<ReturnType<typeof listCostCenters>>>(done => { resolve = done; });
  vi.mocked(listCostCenters).mockReturnValueOnce(response);

  let refresh!: Promise<void>;
  act(() => { refresh = client.invalidateQueries({ queryKey: DOMAIN_QUERIES.costCenters.keys.table }); });
  await waitFor(() => expect(result.current.isFetching).toBe(true));
  expect(result.current.loading).toBe(false);
  expect(result.current.items).toEqual([item]);

  await act(async () => {
    resolve({ items: [{ ...item, name: 'Centro actualizado' }], total: 1, page: 1, pageSize: 10 });
    await refresh;
  });
  await waitFor(() => expect(result.current.items[0]?.name).toBe('Centro actualizado'));
});

it('revalida la página activa sin volver a la página uno', async () => {
  const { result } = renderHook(() => useCostCentersQuery(), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.loading).toBe(false));

  vi.mocked(listCostCenters).mockResolvedValueOnce({ items: [item], total: 21, page: 2, pageSize: 10 });
  act(() => result.current.onPageChange(2));
  await waitFor(() => expect(result.current.loading).toBe(false));
  expect(vi.mocked(listCostCenters).mock.calls.at(-1)?.[0].page).toBe(2);

  let resolve!: (value: Awaited<ReturnType<typeof listCostCenters>>) => void;
  const response = new Promise<Awaited<ReturnType<typeof listCostCenters>>>(done => { resolve = done; });
  vi.mocked(listCostCenters).mockReturnValueOnce(response);
  let refresh!: Promise<void>;
  act(() => { refresh = client.invalidateQueries({ queryKey: DOMAIN_QUERIES.costCenters.keys.table }); });
  await waitFor(() => expect(result.current.isFetching).toBe(true));
  expect(result.current.page).toBe(2);
  expect(vi.mocked(listCostCenters).mock.calls.at(-1)?.[0].page).toBe(2);

  await act(async () => {
    resolve({ items: [item], total: 21, page: 2, pageSize: 10 });
    await refresh;
  });
});
