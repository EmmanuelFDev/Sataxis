// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { CertificationPersonAccessPage, CertificationPersonAccessQuery, CertificationPersonReadScope } from '../domain/certificationPersonRead.types';
import { certificationPersonReadRepository } from '../api/certificationPersonReadRepository';
import { useCertificationPersonAccessPage } from './useCertificationPersonAccessPage';
import { useCertificationPersonIncidentPage } from './useCertificationPersonIncidentPage';

const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
const scope: CertificationPersonReadScope = { runId: 'ejecucion', personId: 'persona', nodeKey: 'rama' };
function accessPage(value: CertificationPersonAccessQuery): CertificationPersonAccessPage {
  return { runId: scope.runId, personPublicId: scope.personId, nodeKey: scope.nodeKey!, page: value.page, pageSize: value.pageSize,
    total: 201, unfilteredTotal: 999, items: [{ key: 'clave-historica', evaluation: {
      canonicalKey: 'clave', personId: 1, accountId: 1, technicalPlatformId: 1, businessApplicationId: 1, accessId: 1,
      accessKind: 'TechnicalPermission', accessCode: 'P-1', accessDisplayName: value.search || 'Acceso histórico', accessComparisonResult: 'Missing',
      expected: true, observed: false, criticality: 'High', recommendation: '', evaluationExplanation: '', expectedSources: [], observedSources: [],
      evidenceAvailable: true, personName: '', employeeNumber: '', accountName: 'cuenta', technicalPlatformName: '', applicationName: '',
      organizationUnitName: '', certificationItemId: 'item', fulfillmentTarget: null, effectiveCapabilities: [], technicalRoleResolutions: [],
      evaluationReasonCode: '', recipientResolution: null, incidentId: 'causa-historica',
    } }] };
}
beforeEach(() => {
  vi.spyOn(certificationPersonReadRepository, 'accesses').mockImplementation(async (_scope, value) => accessPage(value));
  vi.spyOn(certificationPersonReadRepository, 'incidents').mockImplementation(async (selection, value) => ({
    runId: selection.runId, personPublicId: selection.personId, nodeKey: selection.nodeKey ?? '', page: value.page, pageSize: value.pageSize,
    total: 101, unfilteredTotal: 301, items: [{ id: value.selectedIncidentId || 'causa', reasonCode: 'MissingSourceEvidence',
      title: 'Incidencia', message: '', severity: 'Error', affectsResult: true, accountName: 'cuenta', connectorName: 'Conector',
      applications: ['Aplicación histórica'], affectedAccessCount: 300 }],
  }));
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

it('envía página, filtros y orden al servidor y conserva sus totales y sólo sus filas', async () => {
  const { result, rerender } = renderHook(value => useCertificationPersonAccessPage(value), { initialProps: scope, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(result.current).toMatchObject({ total: 201, unfilteredTotal: 999 }); expect(result.current.rows).toHaveLength(1);
  act(() => result.current.changePage(1, 100));
  await waitFor(() => expect(result.current.query.data?.pageSize).toBe(100));
  act(() => result.current.changePage(3, 100));
  await waitFor(() => expect(result.current.query.data?.page).toBe(3));
  expect(result.current.rows).toHaveLength(1);
  act(() => { result.current.changeSearch('Árbol'); result.current.changeFilter('not-evaluable'); result.current.changeSort('account'); });
  await waitFor(() => expect(result.current.rows[0]?.accessDisplayName).toBe('Árbol'));
  expect(certificationPersonReadRepository.accesses).toHaveBeenLastCalledWith(scope, expect.objectContaining({ page: 1, pageSize: 100,
    search: 'Árbol', resultFilter: 'not-evaluable', sortBy: 'account', sortDir: 'asc' }), expect.any(AbortSignal));
  expect(result.current.rows[0]).toMatchObject({ key: 'clave-historica', incidentId: 'causa-historica' });
  rerender({ ...scope, personId: 'otra-persona' });
  await waitFor(() => expect(certificationPersonReadRepository.accesses).toHaveBeenLastCalledWith({ ...scope, personId: 'otra-persona' },
    expect.objectContaining({ page: 1, pageSize: 20, search: '', resultFilter: 'all', sortBy: 'access' }), expect.any(AbortSignal)));
});

it('ignora una búsqueda tardía y retira las páginas al desmontar', async () => {
  let finish: ((value: CertificationPersonAccessPage) => void) | undefined;
  let old: CertificationPersonAccessQuery | undefined;
  vi.mocked(certificationPersonReadRepository.accesses).mockImplementation(async (_selection, value) => {
    if (value.search === 'anterior') { old = value; return new Promise(resolve => { finish = resolve; }); }
    return accessPage(value);
  });
  const { result, unmount } = renderHook(() => useCertificationPersonAccessPage(scope), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  act(() => result.current.changeSearch('anterior')); await waitFor(() => expect(finish).toBeDefined());
  act(() => result.current.changeSearch('vigente')); await waitFor(() => expect(result.current.rows[0]?.accessDisplayName).toBe('vigente'));
  await act(async () => { finish!(accessPage(old!)); }); expect(result.current.rows[0].accessDisplayName).toBe('vigente');
  unmount(); await waitFor(() => expect(clients[0].getQueryCache().getAll()).toHaveLength(0));
});

it('solicita la incidencia elegida antes de paginar y mantiene filtros y orden remotos', async () => {
  const { result } = renderHook(() => useCertificationPersonIncidentPage(scope, 'causa-fuera-de-la-primera-pagina'), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(result.current.rows[0].id).toBe('causa-fuera-de-la-primera-pagina');
  expect(result.current).toMatchObject({ total: 101, unfilteredTotal: 301 });
  act(() => result.current.changePage(3, 20)); await waitFor(() => expect(result.current.page).toBe(3));
  act(() => { result.current.changeSeverity('warning'); result.current.changeSearch('Cuenta'); result.current.changeSort([{ field: 'message', sort: 'desc' }]); });
  await waitFor(() => expect(certificationPersonReadRepository.incidents).toHaveBeenLastCalledWith(scope, expect.objectContaining({ page: 1,
    severity: 'warning', search: 'Cuenta', sortBy: 'message', sortDir: 'desc', selectedIncidentId: 'causa-fuera-de-la-primera-pagina' }), expect.any(AbortSignal)));
});
