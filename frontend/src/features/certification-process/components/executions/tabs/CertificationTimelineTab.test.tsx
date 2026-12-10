// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { certificationExecutionsApi } from '../../../services/certificationExecutionsApi';
import { CertificationTimelineTab } from './CertificationTimelineTab';

const clients: QueryClient[] = [];
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

it('la paginación real cambia los eventos mostrados sin descargar el detalle completo', async () => {
  const fetch = vi.spyOn(certificationExecutionsApi, 'fetchRunEvents').mockImplementation(async (_id, page, pageSize) => ({
    page, pageSize, total: 202, items: Array.from({ length: 100 }, (_, index) => ({
      occurredAt: '2026-11-01T10:00:00Z', stage: 'Queued', title: 'En cola',
      message: `Evento ${String((page - 1) * pageSize + index).padStart(3, '0')}`,
    })),
  }));
  const full = vi.spyOn(certificationExecutionsApi, 'fetchRunDetail').mockRejectedValue(new Error('Detalle completo prohibido.'));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  render(<QueryClientProvider client={client}>
    <CertificationTimelineTab runId="run-a" ianaTimeZone="UTC" />
  </QueryClientProvider>);
  expect(await screen.findByText('Evento 000')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Ir a la página siguiente' }));
  expect(await screen.findByText('Evento 100')).toBeTruthy();
  expect(screen.queryByText('Evento 000')).toBeNull();
  await waitFor(() => expect(fetch).toHaveBeenCalledWith('run-a', 2, 100, expect.any(AbortSignal)));
  expect(full).not.toHaveBeenCalled();
});
