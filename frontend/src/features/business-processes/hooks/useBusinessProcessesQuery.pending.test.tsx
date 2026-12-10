// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import * as repository from '../api/businessProcessesRepository';
import { useBusinessProcessesQuery } from './useBusinessProcessesQuery';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import type { PagedResult } from '@/services/api';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });
const operation = governedOperationSummarySchema.parse({ taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'BusinessProcess', operationType: 'Activate', jobType: 'BusinessProcessModelApplication', status: 'Queued',
  presentationState: 'Queued', summary: 'Activación anterior', requestedAt: '2026-11-08T22:00:00Z', availableAt: '2026-11-08T22:00:00Z',
  isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
const row: BusinessProcessItem = { id: '22222222-2222-4222-8222-222222222222', rowVersion: 'AAAAAAAAAAE=',
  companyId: null, code: 'PROCESO', name: 'Proceso', description: '', status: 'Inactive', governedOperations: [operation] };
const page: PagedResult<BusinessProcessItem> = { items: [row], total: 1, page: 1, pageSize: 10 };

it.each(['actual', 'error'] as const)('conserva las filas pero no acredita la señal de caché mientras consulta el estado %s', async outcome => {
  let resolve!: (value: typeof page) => void; let reject!: (error: Error) => void;
  const read = vi.spyOn(repository, 'listBusinessProcesses').mockImplementation(() => new Promise((yes, no) => { resolve = yes; reject = no; }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData([...DOMAIN_QUERIES.businessProcesses.keys.table, 1, 10, '', 'all', { field: 'name', direction: 'asc' }], page);
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useBusinessProcessesQuery(), { wrapper });
  await waitFor(() => expect(read).toHaveBeenCalledTimes(1));
  expect(result.current.items[0].id).toBe(row.id);
  expect(result.current.governanceReadiness).toBe('loading');
  await act(async () => {
    if (outcome === 'actual') resolve({ ...page, items: [{ ...row, governedOperations: [] }] });
    else reject(new Error('No se pudo leer el estado actual.'));
  });
  await waitFor(() => expect(result.current.governanceReadiness).toBe(outcome === 'actual' ? 'ready' : 'error'));
  expect(result.current.items[0].id).toBe(row.id);
  if (outcome === 'actual') expect(result.current.items[0].governedOperations).toEqual([]);
  client.clear();
});

it('mantiene lista una tabla limpia en caché sin descargar de nuevo su página', async () => {
  const read = vi.spyOn(repository, 'listBusinessProcesses');
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData([...DOMAIN_QUERIES.businessProcesses.keys.table, 1, 10, '', 'all', { field: 'name', direction: 'asc' }],
    { ...page, items: [{ ...row, governedOperations: [] }] });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const { result } = renderHook(() => useBusinessProcessesQuery(), { wrapper });
  await waitFor(() => expect(result.current.governanceReadiness).toBe('ready'));
  expect(result.current.items[0].id).toBe(row.id);
  expect(read).not.toHaveBeenCalled();
  client.clear();
});
