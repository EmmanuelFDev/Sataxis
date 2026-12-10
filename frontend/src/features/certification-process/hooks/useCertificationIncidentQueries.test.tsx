// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { CertificationRunIncidentSummaryDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { useCertificationIncidentDetailQuery } from './useCertificationIncidentDetailQuery';
import { useCertificationRunIncidentsQuery } from './useCertificationRunIncidentsQuery';
import { useCertificationRunIncidentGroupsQuery } from './useCertificationRunIncidentGroupsQuery';

vi.mock('../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: {
  fetchRunIncidents: vi.fn(), fetchIncidentAccesses: vi.fn(), fetchIncidentDeviations: vi.fn(), fetchRunIncidentGroups: vi.fn(),
} }));
const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
const row: CertificationRunIncidentSummaryDto = {
  id: 'causa', rootItemId: 'item-raiz', personId: 'persona', personName: 'Ana', employeeNumber: '1',
  nextStep: 'Revisar', relatedItemCount: 200, relatedDeviationCount: 45,
  incident: { id: 'causa', reasonCode: 'MissingSourceEvidence', title: 'Falta evidencia', message: 'Revisar fuente',
    severity: 'Error', affectsResult: true, accountName: 'cuenta', connectorName: 'SQL', applications: ['Histórica'], affectedAccessCount: 200 },
};
beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(certificationExecutionsApi.fetchRunIncidents).mockImplementation(async (runId, query) => ({
    runId, page: query.page, pageSize: query.pageSize, total: 200,
    counts: { total: 500, withAccesses: 400, withoutAccesses: 100 }, items: [{ ...row, personName: query.search || runId }],
  }));
  vi.mocked(certificationExecutionsApi.fetchIncidentAccesses).mockImplementation(async (runId, _root, incidentId, query) => ({
    runId, incidentId, page: query.page, pageSize: query.pageSize, total: 200, unfilteredTotal: 200, items: [],
  }));
  vi.mocked(certificationExecutionsApi.fetchIncidentDeviations).mockImplementation(async (runId, _root, incidentId, page, pageSize) => ({
    runId, incidentId, page, pageSize, total: 45, items: ['caso-' + page],
  }));
  vi.mocked(certificationExecutionsApi.fetchRunIncidentGroups).mockImplementation(async (runId, page, pageSize) => ({
    runId, page, pageSize, total: 45, incidentCount: 500, items: [],
  }));
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); });

it('consulta causas con filtros y orden globales, conserva conteos y reinicia al cambiar de ejecución', async () => {
  const { result, rerender } = renderHook(({ runId }) => useCertificationRunIncidentsQuery(runId),
    { initialProps: { runId: 'primera' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  act(() => result.current.changePage(3, 20));
  await waitFor(() => expect(result.current.page).toBe(3));
  act(() => { result.current.changeSearch('Ana'); result.current.changeAccessFilter('without-accesses'); result.current.changeSort('affected'); });
  await waitFor(() => expect(result.current.rows[0]?.personName).toBe('Ana'));
  expect(certificationExecutionsApi.fetchRunIncidents).toHaveBeenLastCalledWith('primera', expect.objectContaining({
    page: 1, search: 'Ana', accessFilter: 'without-accesses', sortBy: 'affected', sortDir: 'asc',
  }), expect.any(AbortSignal));
  expect(result.current.counts).toEqual({ total: 500, withAccesses: 400, withoutAccesses: 100 });
  rerender({ runId: 'segunda' });
  await waitFor(() => expect(result.current.query.data?.runId).toBe('segunda'));
  expect(result.current).toMatchObject({ page: 1, search: '', accessFilter: 'all', sort: null });
});

it('carga sólo tres accesos de resumen; la otra pestaña pide su página con filtros y orden al servidor', async () => {
  const { result } = renderHook(() => useCertificationIncidentDetailQuery('ejecucion', row), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.preview.isSuccess && result.current.deviations.isSuccess).toBe(true));
  expect(certificationExecutionsApi.fetchIncidentAccesses).toHaveBeenCalledTimes(1);
  expect(certificationExecutionsApi.fetchIncidentAccesses).toHaveBeenLastCalledWith('ejecucion', 'item-raiz', 'causa',
    expect.objectContaining({ page: 1, pageSize: 3, search: '', resultFilter: 'all' }), expect.any(AbortSignal));
  act(() => result.current.setDeviationPage(2));
  await waitFor(() => expect(result.current.deviations.data?.items).toEqual(['caso-2']));
  act(() => result.current.setActiveTab('affected-accesses'));
  await waitFor(() => expect(result.current.accesses.isSuccess).toBe(true));
  act(() => result.current.changePage(4));
  await waitFor(() => expect(result.current.accesses.data?.page).toBe(4));
  act(() => { result.current.changeSearch('SAP'); result.current.changeFilter('not-evaluable'); result.current.changeSort([{ field: 'accessDisplayName', sort: 'desc' }]); });
  await waitFor(() => expect(result.current.accesses.isSuccess).toBe(true));
  expect(certificationExecutionsApi.fetchIncidentAccesses).toHaveBeenLastCalledWith('ejecucion', 'item-raiz', 'causa',
    expect.objectContaining({ page: 1, pageSize: 20, search: 'SAP', resultFilter: 'not-evaluable', sortBy: 'accessDisplayName', sortDir: 'desc' }), expect.any(AbortSignal));
});

it('no consulta accesos ni casos cuando la incidencia no tiene referencias', async () => {
  renderHook(() => useCertificationIncidentDetailQuery('ejecucion', { ...row, relatedDeviationCount: 0,
    incident: { ...row.incident, affectedAccessCount: 0 } }), { wrapper: wrapper() });
  expect(certificationExecutionsApi.fetchIncidentAccesses).not.toHaveBeenCalled();
  expect(certificationExecutionsApi.fetchIncidentDeviations).not.toHaveBeenCalled();
});

it('pagina grupos sin derivar el total de incidencias de una página y conserva el orden en SQL', async () => {
  const { result, rerender } = renderHook(({ runId }) => useCertificationRunIncidentGroupsQuery(runId),
    { initialProps: { runId: 'primera' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(result.current.query.data?.incidentCount).toBe(500);
  act(() => result.current.changePage(2));
  await waitFor(() => expect(result.current.query.data?.page).toBe(2));
  act(() => result.current.changeSort([{ field: 'incidentCount', sort: 'desc' }]));
  await waitFor(() => expect(certificationExecutionsApi.fetchRunIncidentGroups).toHaveBeenLastCalledWith(
    'primera', 1, 20, 'incidentCount', 'desc', expect.any(AbortSignal)));
  rerender({ runId: 'segunda' });
  await waitFor(() => expect(result.current.query.data?.runId).toBe('segunda'));
  expect(result.current.selection).toMatchObject({ page: 1, sortBy: '', sortDir: 'asc' });
});
