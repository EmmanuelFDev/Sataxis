// @vitest-environment jsdom
import { renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { beforeEach, expect, it, vi } from 'vitest';
import { getAccountDiscoveryCoverage, getAccountDiscoveryRun, getAccountDiscoveryRunTable } from './accountDiscoveryRepository';
import type { AccountDiscoveryExecutionSummary, AccountDiscoveryRunTablePage } from './accountDiscoveryTypes';
import { useAccountDiscoveryCoverage, useAccountDiscoveryRunTable } from './useAccountDiscovery';

vi.mock('./accountDiscoveryRepository', () => ({
  getAccountDiscoveryCoverage: vi.fn(), getAccountDiscoveryRunTable: vi.fn(), getAccountDiscoveryRun: vi.fn(),
  getAccountDiscoveryPreviewJob: vi.fn(), getAccountDiscoveryObservations: vi.fn(),
}));
function row(id: string): AccountDiscoveryExecutionSummary {
  return { id, connectorId: 'conector', connectorName: 'Conector', status: 'Complete', error: '',
    policy: { connectorId: 'conector', mode: 'Disabled', source: 'Disabled', policy: null, revision: 'r', requiredVariables: [], coverageMessage: '' },
    sourceRevision: 'r', externalScope: 'ámbito', externalAccountIdType: 'ExternalId', coverageCount: 10000,
    enumeratedCount: 20000, comparedCount: 10000, batchCount: 20, elapsedMilliseconds: 1000,
    enumerationComplete: true, startedAt: '2026-10-01T00:00:00Z', finishedAt: '2026-10-01T00:01:00Z', diagnostic: null };
}
function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, wrapper };
}
beforeEach(() => vi.clearAllMocks());

it('pide filtro, orden y página remotos sin descargar coberturas y cancela la página sustituida', async () => {
  const signals: AbortSignal[] = [];
  let resolveFirst!: (value: AccountDiscoveryRunTablePage) => void;
  vi.mocked(getAccountDiscoveryRunTable).mockImplementation(async (_runId, request, signal) => {
    if (signal) signals.push(signal);
    if (request.page === 1) return new Promise(resolve => { resolveFirst = resolve; });
    return { items: [row('pagina-2')], contextItems: [row('seleccionada')], total: 600, page: request.page, pageSize: request.pageSize };
  });
  const { wrapper, client } = setup();
  const request = { page: 1, pageSize: 100, search: 'política', status: 'complete', sortBy: 'coverage', sortDir: 'desc' as const, contextId: 'seleccionada' };
  const hook = renderHook(({ page }) => useAccountDiscoveryRunTable('ejecucion', { ...request, page }), { wrapper, initialProps: { page: 1 } });
  await waitFor(() => expect(signals).toHaveLength(1));
  hook.rerender({ page: 2 });
  await waitFor(() => expect(hook.result.current.data?.items[0]?.id).toBe('pagina-2'));
  expect(signals[0]?.aborted).toBe(true);
  expect(getAccountDiscoveryRunTable).toHaveBeenLastCalledWith('ejecucion', { ...request, page: 2 }, expect.any(AbortSignal));
  expect(hook.result.current.data?.contextItems[0]?.id).toBe('seleccionada');
  resolveFirst({ items: [row('respuesta-antigua')], contextItems: [], total: 600, page: 1, pageSize: 100 });
  await waitFor(() => expect(hook.result.current.data?.items[0]?.id).toBe('pagina-2'));
  expect(getAccountDiscoveryRun).not.toHaveBeenCalled();
  expect(getAccountDiscoveryCoverage).not.toHaveBeenCalled();
  hook.unmount(); client.clear();
});

it('consulta cobertura sólo al abrir su pestaña y envía página y orden globales', async () => {
  vi.mocked(getAccountDiscoveryCoverage).mockResolvedValue({ items: [], total: 10000, page: 2, pageSize: 100 });
  const { wrapper, client } = setup();
  const hook = renderHook(({ enabled }) => useAccountDiscoveryCoverage('descubrimiento', 2, 100, 'includedAccounts', 'desc', enabled),
    { wrapper, initialProps: { enabled: false } });
  expect(getAccountDiscoveryCoverage).not.toHaveBeenCalled();
  hook.rerender({ enabled: true });
  await waitFor(() => expect(hook.result.current.data?.total).toBe(10000));
  expect(getAccountDiscoveryCoverage).toHaveBeenCalledWith('descubrimiento', 2, 100, 'includedAccounts', 'desc', expect.any(AbortSignal));
  expect(getAccountDiscoveryRun).not.toHaveBeenCalled();
  hook.unmount(); client.clear();
});
