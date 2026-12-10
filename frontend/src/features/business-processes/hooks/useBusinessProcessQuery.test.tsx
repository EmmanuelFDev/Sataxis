// @vitest-environment jsdom
import { act, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { useBusinessProcessQuery } from './useBusinessProcessQuery';

afterEach(() => vi.restoreAllMocks());

it('espera la lectura de detalle y no reinstala su estado sobre una tabla más nueva', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const pending = governedOperationSummarySchema.parse({
    taskId: '22222222-2222-4222-8222-222222222222', entityType: 'BusinessProcess', operationType: 'UpdateAttributes',
    actionLabel: 'Edición', jobType: 'AccessModelReconciliation', status: 'Queued', presentationState: 'Queued', summary: '',
    requestedAt: '2026-11-05T12:00:00Z', availableAt: '2026-11-05T12:00:00Z', isPending: true, isTerminal: false,
    blocksEntityOperations: true, applied: false, effectiveState: 'Pending',
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
  });
  const item: BusinessProcessItem = { id, code: 'PROC', name: 'Proceso', description: '', companyId: null,
    status: 'Active', rowVersion: 'version', governedOperations: [], pendingOperations: [pending] };
  let resolve!: (value: BusinessProcessItem) => void;
  vi.spyOn(api, 'get').mockReturnValue(new Promise<BusinessProcessItem>(done => { resolve = done; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const tableKey = [...DOMAIN_QUERIES.businessProcesses.keys.table, { page: 1 }];
  const table = () => client.getQueryData<{ items: BusinessProcessItem[] }>(tableKey)!.items[0];
  client.setQueryData(DOMAIN_QUERIES.businessProcesses.keys.item(id), item, { updatedAt: 100 });
  client.setQueryData(tableKey, { items: [{ ...item, pendingOperations: [] }], total: 1 }, { updatedAt: 200 });
  const hook = renderHook(() => useBusinessProcessQuery(id), {
    wrapper: ({ children }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>,
  });
  expect(table().pendingOperations).toEqual([]);
  await act(async () => resolve(item));
  await waitFor(() => expect(table().pendingOperations).toEqual([pending]));
  act(() => client.setQueryData(tableKey, { items: [{ ...item, pendingOperations: [] }], total: 1 },
    { updatedAt: hook.result.current.dataUpdatedAt + 1 }));
  expect(table().pendingOperations).toEqual([]);
  hook.unmount();
  client.clear();
});
