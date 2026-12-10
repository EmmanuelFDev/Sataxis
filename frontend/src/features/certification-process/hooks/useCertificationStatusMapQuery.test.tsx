// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { useCertificationStatusMapQuery } from './useCertificationStatusMapQuery';

vi.mock('@/services/api', () => ({ api: { raw: vi.fn() } }));
const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.resetAllMocks(); });

it('consulta páginas de 28 Identidades evaluables; conserva el máximo global y reinicia al cambiar de ejecución', async () => {
  vi.mocked(api.raw).mockImplementation(async url => {
    const query = new URL(String(url), 'https://prueba.local').searchParams;
    return { page: Number(query.get('page')), pageSize: 28, totalCount: 5000, maximumDeviationCount: 91, items: [] } as never;
  });
  const { result, rerender } = renderHook(({ runId }) => useCertificationStatusMapQuery(runId),
    { initialProps: { runId: 'ejecucion-1' }, wrapper: wrapper() });
  await waitFor(() => expect(result.current.query.isSuccess).toBe(true));
  const initialUrl = String(vi.mocked(api.raw).mock.calls[0][0]);
  expect(initialUrl).toContain('pageSize=28'); expect(initialUrl).toContain('excludeIncomplete=true');
  expect(result.current.query.data?.maximumDeviationCount).toBe(91);
  act(() => result.current.changePage(2));
  await waitFor(() => expect(result.current.query.data?.page).toBe(2));
  rerender({ runId: 'ejecucion-2' });
  await waitFor(() => expect(result.current.query.data?.page).toBe(1));
  expect(vi.mocked(api.raw).mock.calls.at(-1)?.[0]).toContain('ejecucion-2/persons?page=1');
});

it('cancela la página superada y una respuesta tardía no reemplaza la página actual', async () => {
  let finishOld: ((value: unknown) => void) | undefined;
  let oldSignal: AbortSignal | undefined;
  vi.mocked(api.raw).mockImplementation(async (_url, options) => {
    if (String(_url).includes('page=1&')) {
      oldSignal = options?.signal ?? undefined;
      return new Promise(resolve => { finishOld = resolve; }) as never;
    }
    return { page: 2, pageSize: 28, totalCount: 5000, maximumDeviationCount: 91, items: [] } as never;
  });
  const { result } = renderHook(() => useCertificationStatusMapQuery('ejecucion-1'), { wrapper: wrapper() });
  await waitFor(() => expect(finishOld).toBeDefined());
  act(() => result.current.changePage(2));
  await waitFor(() => expect(result.current.query.data?.page).toBe(2));
  expect(oldSignal?.aborted).toBe(true);
  await act(async () => { finishOld?.({ page: 1, pageSize: 28, totalCount: 5000, maximumDeviationCount: 91, items: [] }); });
  expect(result.current.query.data?.page).toBe(2);
});
