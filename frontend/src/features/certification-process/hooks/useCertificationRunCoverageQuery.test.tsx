// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import type { CertificationRunCoveragePageDto, CertificationRunCoverageQuery } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { useCertificationRunCoverageQuery } from './useCertificationRunCoverageQuery';

vi.mock('../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: { fetchRunCoverage: vi.fn() } }));
const firstRun = '00000000-0000-0000-0000-000000000001' as EntityId;
const secondRun = '00000000-0000-0000-0000-000000000002' as EntityId;
const clients: QueryClient[] = [];
const response = (runId: EntityId, query: CertificationRunCoverageQuery): CertificationRunCoveragePageDto => ({
  runId, dimension: query.dimension, page: query.page, pageSize: query.pageSize, total: 120, unfilteredTotal: 120,
  items: [{ id: query.search || 'plataforma', label: query.search || 'Plataforma', people: 1, completelyEvaluatedPeople: 1,
    coverageIncompletePeople: 0, applicableAccesses: 1, evaluatedAccesses: 1, compliantAccesses: 1,
    notEvaluableAccesses: 0, accessFindings: 0, accountFindings: 0, hasIncompleteEvidence: false }],
});
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(certificationExecutionsApi.fetchRunCoverage).mockImplementation(async (runId, query) => response(runId, query));
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); });

it('envía búsqueda, orden y páginas al servidor; cambia de ejecución sin conservar el filtro anterior', async () => {
  const { result, rerender } = renderHook(({ runId }) => useCertificationRunCoverageQuery(runId, 'platform'),
    { initialProps: { runId: firstRun }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  act(() => result.current.changePage(1, 100));
  await waitFor(() => expect(result.current.query.data?.pageSize).toBe(100));
  act(() => result.current.changePage(2));
  await waitFor(() => expect(result.current.query.data?.page).toBe(2));
  act(() => result.current.changeSearch('Área 2'));
  await waitFor(() => expect(result.current.query.data?.items[0].label).toBe('Área 2'));
  expect(result.current.selection).toMatchObject({ page: 1, pageSize: 5, search: 'Área 2' });
  act(() => result.current.changeSort('accessFindings', 'desc'));
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(certificationExecutionsApi.fetchRunCoverage).toHaveBeenLastCalledWith(firstRun,
    expect.objectContaining({ search: 'Área 2', sortBy: 'accessFindings', sortDir: 'desc', page: 1 }), expect.any(AbortSignal));
  rerender({ runId: secondRun });
  await waitFor(() => expect(result.current.query.data?.runId).toBe(secondRun));
  expect(result.current.selection).toMatchObject({ search: '', sortBy: 'label', sortDir: 'asc', page: 1, pageSize: 5 });
});

it('una respuesta tardía de otra búsqueda no reemplaza la página vigente', async () => {
  let completeOld: ((page: CertificationRunCoveragePageDto) => void) | undefined;
  let oldQuery: CertificationRunCoverageQuery | undefined;
  vi.mocked(certificationExecutionsApi.fetchRunCoverage).mockImplementation(async (runId, query) => {
    if (query.search === 'anterior') {
      oldQuery = query;
      return new Promise(resolve => { completeOld = resolve; });
    }
    return response(runId, query);
  });
  const { result } = renderHook(() => useCertificationRunCoverageQuery(firstRun, 'organization'), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  act(() => result.current.changeSearch('anterior'));
  await waitFor(() => expect(completeOld).toBeDefined());
  act(() => result.current.changeSearch('vigente'));
  await waitFor(() => expect(result.current.query.data?.items[0].label).toBe('vigente'));
  await act(async () => { completeOld!(response(firstRun, oldQuery!)); });
  expect(result.current.query.data?.items[0].label).toBe('vigente');
});
