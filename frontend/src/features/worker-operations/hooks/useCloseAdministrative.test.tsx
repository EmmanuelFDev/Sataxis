// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import type { ReactNode } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi } from '../api/workerOperationsApi';
import { useCloseAdministrative } from './useCloseAdministrative';

vi.mock('@/shared/hooks/useToastNotification', () => ({ useToastNotification: () => ({ notifySuccess: vi.fn() }) }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('actualiza las superficies activas de tabla y ficha sin cargar catálogos inactivos', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  let pending = 1;
  const table = vi.fn(async () => pending);
  const detail = vi.fn(async () => pending);
  const inactive = DOMAIN_QUERIES.persons.keys.domain;
  client.setQueryData([...inactive, 'inactiva'], 1);
  vi.spyOn(workerOperationsApi, 'closeAdministrative').mockImplementation(async () => {
    pending = 0;
    return { id: '11111111-1111-4111-8111-111111111111', queueName: 'IamAccess', jobType: 'AccessModelReconciliation',
      operationType: 'SynchronizeAccess', operationVersion: 1, status: 'Completed', priority: 'Normal', priorityWeight: 0,
      payloadJson: '{}', requestSource: 'SATAxis', entityType: 'Person', correlationId: '', availableAt: '', lockedByWorkerName: '',
      attempts: 1, maxAttempts: 3, progressPercent: 100, progressCurrent: 1, progressTotal: 1, progressMessage: '',
      waitingForResource: '', waitingReasonCode: '', pauseRequested: false, pauseReason: '', cancelRequested: false,
      cancelReason: '', resultJson: '{}', errorMessage: '' };
  });
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const hook = renderHook(() => ({
    table: useQuery({ queryKey: ['tabla-pendientes'], queryFn: table, meta: { governedOperationSurface: true } }),
    detail: useQuery({ queryKey: ['ficha-pendientes'], queryFn: detail, meta: { governedOperationSurface: true } }),
    close: useCloseAdministrative(),
  }), { wrapper });
  await waitFor(() => expect(hook.result.current.detail.data).toBe(1));
  await act(() => hook.result.current.close.mutateAsync({ id: '11111111-1111-4111-8111-111111111111',
    request: { rowVersion: 'version', scopeVersion: 'alcance', reason: 'Revisado', acknowledgeUnchangedOutcome: true } }));
  await waitFor(() => {
    expect(hook.result.current.table.data).toBe(0);
    expect(hook.result.current.detail.data).toBe(0);
  });
  expect(table).toHaveBeenCalledTimes(2);
  expect(detail).toHaveBeenCalledTimes(2);
  expect(client.getQueryData([...inactive, 'inactiva'])).toBe(1);
  expect(client.getQueryState([...inactive, 'inactiva'])?.isInvalidated).toBe(true);
  client.clear();
});
