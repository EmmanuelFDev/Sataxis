// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import type { CertificationRunEventPageDto } from '../domain/certificationExecution.types';
import { useCertificationRunEventsQuery } from './useCertificationRunEventsQuery';

const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  client.setQueryData(DOMAIN_QUERIES.certificationCampaignRuns.keys.item('run-a'), { cachedFullDetail: true });
  return { client, Wrapper: ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider> };
}
function response(runId: string, page: number, pageSize: number): CertificationRunEventPageDto {
  return { page, pageSize, total: 202, items: [{ occurredAt: '2026-11-01T10:00:00Z', stage: 'Queued', title: 'En cola', message: `${runId}/${page}` }] };
}

it('consulta sólo la página activa y no observa ni descarga el detalle completo', async () => {
  const fetch = vi.spyOn(certificationExecutionsApi, 'fetchRunEvents').mockImplementation(async (id, page, size) => response(id, page, size));
  const full = vi.spyOn(certificationExecutionsApi, 'fetchRunDetail').mockRejectedValue(new Error('No se debe descargar el detalle completo.'));
  const { client, Wrapper } = wrapper();
  const { result, rerender } = renderHook(({ enabled }) => useCertificationRunEventsQuery('run-a', enabled),
    { initialProps: { enabled: false }, wrapper: Wrapper });
  expect(fetch).not.toHaveBeenCalled();
  rerender({ enabled: true });
  await waitFor(() => expect(result.current.query.data?.items[0].message).toBe('run-a/1'));
  expect(fetch).toHaveBeenCalledWith('run-a', 1, 100, expect.any(AbortSignal));
  expect(client.getQueryCache().find({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.item('run-a'), exact: true })?.getObserversCount()).toBe(0);
  act(() => result.current.changePage(2, 100));
  await waitFor(() => expect(result.current.query.data?.items[0].message).toBe('run-a/2'));
  await waitFor(() => expect(client.getQueryCache().find({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.events('run-a', 1, 100), exact: true })).toBeUndefined());
  expect(full).not.toHaveBeenCalled();
});

it('cambiar ejecución reinicia la página y descarta una respuesta tardía de otro alcance', async () => {
  let finishOld!: (data: CertificationRunEventPageDto) => void;
  const fetch = vi.spyOn(certificationExecutionsApi, 'fetchRunEvents').mockImplementation((id, page, size) =>
    id === 'run-a' && page === 2 ? new Promise(resolve => { finishOld = resolve; }) : Promise.resolve(response(id, page, size)));
  const { Wrapper } = wrapper();
  const { result, rerender } = renderHook(({ id }) => useCertificationRunEventsQuery(id),
    { initialProps: { id: 'run-a' }, wrapper: Wrapper });
  await waitFor(() => expect(result.current.query.data?.page).toBe(1));
  act(() => result.current.changePage(2, 100));
  await waitFor(() => expect(fetch).toHaveBeenCalledWith('run-a', 2, 100, expect.any(AbortSignal)));
  rerender({ id: 'run-b' });
  await waitFor(() => expect(result.current.query.data?.items[0].message).toBe('run-b/1'));
  await act(async () => { finishOld(response('run-a', 2, 100)); });
  expect(result.current.page).toBe(1);
  expect(result.current.query.data?.items[0].message).toBe('run-b/1');
});

it('un error al refrescar conserva la página ya leída', async () => {
  const fetch = vi.spyOn(certificationExecutionsApi, 'fetchRunEvents').mockResolvedValue(response('run-a', 1, 100));
  const { Wrapper } = wrapper();
  const { result } = renderHook(() => {
    const view = useCertificationRunEventsQuery('run-a');
    // Observar el estado durante render, igual que el componente real. React
    // Query sólo notifica las propiedades consumidas por el observador.
    return { ...view, refetchFailed: view.query.isRefetchError };
  }, { wrapper: Wrapper });
  await waitFor(() => expect(result.current.query.data?.items[0].message).toBe('run-a/1'));
  fetch.mockRejectedValue(new Error('No se pudo refrescar.'));
  await act(async () => { await result.current.query.refetch(); });
  await waitFor(() => expect(result.current.refetchFailed).toBe(true));
  expect(result.current.query.data?.items[0].message).toBe('run-a/1');
});
