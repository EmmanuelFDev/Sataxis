// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { certificationExecutionsApi } from '../../../services/certificationExecutionsApi';
import { CertificationRunItemQuery } from './CertificationRunItemQuery';

vi.mock('../../../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: {
  fetchRunItem: vi.fn(), fetchRunDetail: vi.fn(),
} }));

const runId = '00000000-0000-0000-0000-000000000001' as EntityId;
const clients: QueryClient[] = [];
function client() {
  const value = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(value); return value;
}
beforeEach(() => vi.resetAllMocks());
afterEach(() => { cleanup(); clients.splice(0).forEach(value => value.clear()); });

it('consulta el ítem y muestra ausencia sin descargar el detalle completo', async () => {
  let finish!: (value: null) => void;
  vi.mocked(certificationExecutionsApi.fetchRunItem).mockImplementation(() => new Promise(resolve => { finish = resolve; }));
  render(<QueryClientProvider client={client()}><CertificationRunItemQuery runId={runId} itemId="item-1" /></QueryClientProvider>);
  expect(screen.getByRole('status').textContent).toContain('Cargando ítem');
  await waitFor(() => expect(certificationExecutionsApi.fetchRunItem).toHaveBeenCalledWith(runId, 'item-1', expect.any(AbortSignal)));
  finish(null);
  await screen.findByText('El ítem ya no está disponible en esta ejecución.');
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('mantiene el error visible y permite reintentar la consulta puntual', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunItem).mockRejectedValueOnce(new Error('Fallo de consulta')).mockResolvedValueOnce(null);
  render(<QueryClientProvider client={client()}><CertificationRunItemQuery runId={runId} itemId="item-2" /></QueryClientProvider>);
  await screen.findByRole('alert');
  expect(screen.getByText('Fallo de consulta')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await screen.findByText('El ítem ya no está disponible en esta ejecución.');
  expect(certificationExecutionsApi.fetchRunItem).toHaveBeenCalledTimes(2);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('cancela el ítem anterior al cambiar el destino', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunItem).mockImplementation(() => new Promise(() => {}));
  const queryClient = client();
  const view = render(<QueryClientProvider client={queryClient}><CertificationRunItemQuery runId={runId} itemId="anterior" /></QueryClientProvider>);
  await waitFor(() => expect(certificationExecutionsApi.fetchRunItem).toHaveBeenCalledTimes(1));
  const oldSignal = vi.mocked(certificationExecutionsApi.fetchRunItem).mock.calls[0][2];
  view.rerender(<QueryClientProvider client={queryClient}><CertificationRunItemQuery runId={runId} itemId="nuevo" /></QueryClientProvider>);
  await waitFor(() => expect(certificationExecutionsApi.fetchRunItem).toHaveBeenCalledTimes(2));
  expect(oldSignal?.aborted).toBe(true);
  expect(vi.mocked(certificationExecutionsApi.fetchRunItem).mock.calls[1][1]).toBe('nuevo');
});
