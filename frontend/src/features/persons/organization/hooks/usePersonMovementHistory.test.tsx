// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { usePersonMovementHistory } from './usePersonMovementHistory';

const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); });

it('carga sólo representante inicialmente, pagina al abrir y retira páginas de caché', async () => {
  const request = vi.spyOn(api, 'raw').mockImplementation(async (url) => {
    const query = new URL(String(url), 'http://local').searchParams;
    return { page: Number(query.get('page')), pageSize: Number(query.get('pageSize')), total: 133,
      hasActiveWork: true, representative: null, items: [] };
  });
  const { result, rerender } = renderHook(value => usePersonMovementHistory(value.person, value.movement), {
    initialProps: { person: 'persona', movement: 'movimiento' }, wrapper: wrapper(),
  });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(request.mock.calls[0][0]).toContain('page=1&pageSize=1');
  act(() => result.current.open());
  await waitFor(() => expect(result.current.query.data?.pageSize).toBe(20));
  act(() => result.current.changePage(7, 20));
  await waitFor(() => expect(result.current.query.data?.page).toBe(7));
  expect(result.current.query.data?.total).toBe(133);
  await waitFor(() => expect(clients[0].getQueryCache().getAll()).toHaveLength(1));
  rerender({ person: 'otra-persona', movement: 'otro-movimiento' });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  expect(request.mock.calls.at(-1)?.[0]).toContain('/otra-persona/organizationalmovements/otro-movimiento/history?page=1&pageSize=1');
  expect(request.mock.calls.at(-1)?.[1]?.signal).toBeInstanceOf(AbortSignal);
});
