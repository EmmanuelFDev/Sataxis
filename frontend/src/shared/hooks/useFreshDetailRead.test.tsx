// @vitest-environment jsdom
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { useFreshDetailRead } from './useFreshDetailRead';

type Detail = { name: string };

function DetailView({ id, load }: { id: string | null; load: () => Promise<Detail> }) {
  const query = useQuery({
    queryKey: ['fresh-detail', id],
    queryFn: load,
    enabled: Boolean(id),
    staleTime: 0,
    refetchOnMount: 'always',
  });
  const fresh = useFreshDetailRead(id, query);
  return <p>{!id ? 'Cerrado' : fresh.data?.name ?? (fresh.isLoading ? 'Cargando' : 'Error')}</p>;
}

afterEach(cleanup);

it('espera al servidor aunque haya un detalle en la caché al abrir', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(['fresh-detail', '1'], { name: 'Versión anterior' });
  let finish!: (detail: Detail) => void;
  const load = vi.fn(() => new Promise<Detail>(resolve => { finish = resolve; }));
  render(<QueryClientProvider client={client}><DetailView id="1" load={load} /></QueryClientProvider>);

  expect(screen.getByText('Cargando')).toBeTruthy();
  expect(screen.queryByText('Versión anterior')).toBeNull();
  await waitFor(() => expect(load).toHaveBeenCalledTimes(1));
  await act(async () => finish({ name: 'Versión actual' }));
  expect(await screen.findByText('Versión actual')).toBeTruthy();
});

it('vuelve a leer el mismo ID si otra sesión cambió el registro entre aperturas', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  let finishSecond!: (detail: Detail) => void;
  const load = vi.fn()
    .mockResolvedValueOnce({ name: 'Antes' })
    .mockImplementationOnce(() => new Promise<Detail>(resolve => { finishSecond = resolve; }));
  const view = (id: string | null) =>
    <QueryClientProvider client={client}><DetailView id={id} load={load} /></QueryClientProvider>;
  const { rerender } = render(view('1'));
  expect(await screen.findByText('Antes')).toBeTruthy();
  rerender(view(null));
  expect(screen.getByText('Cerrado')).toBeTruthy();
  rerender(view('1'));

  expect(screen.getByText('Cargando')).toBeTruthy();
  expect(screen.queryByText('Antes')).toBeNull();
  await waitFor(() => expect(load).toHaveBeenCalledTimes(2));
  await act(async () => finishSecond({ name: 'Después' }));
  expect(await screen.findByText('Después')).toBeTruthy();
});
