// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { CertificationRunFindingPageDto, CertificationRunFindingQuery } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { useCertificationRunFindingsQuery } from './useCertificationRunFindingsQuery';
import { certificationPersonReadRepository } from '@/features/campaigns/api/certificationPersonReadRepository';

vi.mock('../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: { fetchRunFindings: vi.fn() } }));
const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
function response(runId: string, query: CertificationRunFindingQuery): CertificationRunFindingPageDto {
  return { runId, page: query.page, pageSize: query.pageSize, total: 120, unfilteredTotal: 401,
    groups: [{ key: 'account', label: 'Desvíos de Cuentas', count: 120 }],
    persons: [{ id: '40000000-0000-0000-0000-000000000001', name: 'Nombre histórico', employeeNumber: '1' }], items: [{
      deviation: { id: 'caso-1', itemId: 'item-1', deviationNumber: 'DES-1', type: 'Excess', status: 'Open',
        severity: 'High', description: 'Descripción histórica', recommendation: 'Investigate', personId: 1, accountId: 2,
        technicalPlatformId: 3, businessApplicationId: 4, technicalPermissionId: null,
        personPublicId: '40000000-0000-0000-0000-000000000001', personDisplayName: 'Nombre histórico',
        employeeNumber: '1', accountName: 'cuenta', technicalPlatformName: 'Plataforma histórica', applicationName: 'Aplicación histórica',
        permissionName: '', findingType: 'Excess', justification: 'Descripción histórica', businessApplicationPublicId: null,
        technicalRoleId: null, roleName: '', createdAt: null, updatedAt: null, dueDate: null, accessDisplayName: 'cuenta', accessCode: '' },
      category: 'account', criticalityLabel: 'Alta', statusLabel: 'Abierto', resultTitle: query.search || 'Cuenta excedente: cuenta',
      explanation: 'Explicación histórica', recommendationLabel: 'Investigar', applicationLabel: 'Aplicación histórica', searchText: 'historica',
    }] };
}
beforeEach(() => { vi.resetAllMocks();vi.mocked(certificationExecutionsApi.fetchRunFindings).mockImplementation(async (runId, query) => response(runId, query)); });
afterEach(() => { cleanup();clients.splice(0).forEach(client => client.clear()); });

it('restringe Desvíos a la Persona y rama sin solicitar la colección global', async () => {
  const personQuery = vi.spyOn(certificationPersonReadRepository, 'findings').mockImplementation(async (scope, query) => response(scope.runId, query));
  const { result, rerender } = renderHook(({ personId, nodeKey }) => useCertificationRunFindingsQuery('ejecucion', { personId, nodeKey }),
    { initialProps: { personId: 'persona', nodeKey: 'rama' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(certificationExecutionsApi.fetchRunFindings).not.toHaveBeenCalled();
  act(() => result.current.table.changeSearch('histórica'));
  await waitFor(() => expect(personQuery).toHaveBeenLastCalledWith({ runId: 'ejecucion', personId: 'persona', nodeKey: 'rama' },
    expect.objectContaining({ search: 'histórica' }), expect.any(AbortSignal)));
  rerender({ personId: 'persona', nodeKey: 'otra-rama' });
  await waitFor(() => expect(personQuery).toHaveBeenLastCalledWith({ runId: 'ejecucion', personId: 'persona', nodeKey: 'otra-rama' },
    expect.objectContaining({ page: 1, search: '' }), expect.any(AbortSignal)));
  personQuery.mockRestore();
});

it('usa los conteos y la presentación del servidor y aplica filtros/orden antes de cambiar de página', async () => {
  const { result, rerender } = renderHook(({ runId }) => useCertificationRunFindingsQuery(runId),
    { initialProps: { runId: 'primera' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(result.current.table).toMatchObject({ total: 120, unfilteredTotal: 401,
    groups: [{ key: 'account', label: 'Desvíos de Cuentas', count: 120 }],
    persons: [{ id: '40000000-0000-0000-0000-000000000001', name: 'Nombre histórico' }] });
  expect(result.current.table.visibleRows).toHaveLength(1);
  expect(result.current.table.visibleRows[0]).toMatchObject({ personDisplayName: 'Nombre histórico', explanation: 'Explicación histórica' });
  act(() => result.current.table.changePage(3, 50));
  await waitFor(() => expect(result.current.table.page).toBe(3));
  act(() => { result.current.table.setFilter('application', '00000000-0000-0000-0000-000000000042');
    result.current.table.setFilter('person', '40000000-0000-0000-0000-000000000001');
    result.current.table.setFilter('status', 'closed');result.current.table.setFilter('category', 'account');
    result.current.table.setFilter('criticality', 'High');result.current.table.changeGrouping('criticality');
    result.current.table.changeSearch('Histórica');result.current.table.changeSort('createdAt'); });
  await waitFor(() => expect(result.current.table.visibleRows[0]?.resultTitle).toBe('Histórica'));
  expect(certificationExecutionsApi.fetchRunFindings).toHaveBeenLastCalledWith('primera', expect.objectContaining({
    page: 1, pageSize: 50, applicationId: '00000000-0000-0000-0000-000000000042',
    personId: '40000000-0000-0000-0000-000000000001', status: 'closed', category: 'account',
    criticality: 'High', grouping: 'criticality', search: 'Histórica', sortBy: 'createdAt', sortDir: 'asc',
  }), expect.any(AbortSignal));
  rerender({ runId: 'segunda' });
  await waitFor(() => expect(result.current.query.data?.runId).toBe('segunda'));
  expect(result.current.table).toMatchObject({ page: 1, search: '', grouping: 'type',
    filters: { application: 'all', person: 'all', status: 'all', category: 'all', criticality: 'all' } });
});

it('descarta respuestas tardías de otra búsqueda y libera su página al desmontar', async () => {
  let finish: ((value: CertificationRunFindingPageDto) => void) | undefined;
  let old: CertificationRunFindingQuery | undefined;
  vi.mocked(certificationExecutionsApi.fetchRunFindings).mockImplementation(async (runId, query) => {
    if (query.search === 'anterior') { old = query;return new Promise(resolve => { finish = resolve; }); }
    return response(runId, query);
  });
  const { result, unmount } = renderHook(() => useCertificationRunFindingsQuery('ejecucion'), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  act(() => result.current.table.changeSearch('anterior'));
  await waitFor(() => expect(finish).toBeDefined());
  act(() => result.current.table.changeSearch('vigente'));
  await waitFor(() => expect(result.current.table.visibleRows[0]?.resultTitle).toBe('vigente'));
  await act(async () => { finish!(response('ejecucion', old!)); });
  expect(result.current.table.visibleRows[0].resultTitle).toBe('vigente');
  const client = clients[0];unmount();
  await waitFor(() => expect(client.getQueryCache().findAll({ queryKey: ['certificationCampaignRuns', 'item', 'ejecucion', 'findings'] })).toHaveLength(0));
});
