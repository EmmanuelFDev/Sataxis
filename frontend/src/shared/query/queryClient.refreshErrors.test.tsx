// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { Toaster, toast } from 'sonner';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { createSataxisQueryClient } from './queryClient';
import { queryErrorNotification } from './queryErrorNotification';

const title = 'No se pudieron actualizar las opciones.';
const failure = new Error('No se pudo conectar con la API. Se mantiene la última información disponible mientras se recupera la conexión. Verifique el servicio y la conexión del navegador antes de volver a intentar la consulta.');
let client: ReturnType<typeof createSataxisQueryClient>;
let testCase = 0;

function keyFor(name: string) {
  return ['query-refresh-errors', String(testCase), name] as const;
}

beforeEach(() => {
  testCase++;
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: false, media: query, addListener: vi.fn(), removeListener: vi.fn(),
    addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn(),
  }));
  client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { retry: false, staleTime: 0 } });
  render(<><Toaster /><SataxisDialogHost /></>);
});

afterEach(async () => {
  try {
    await act(async () => { toast.dismiss(); });
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Cerrar notificación' })).toBeNull(), { timeout: 3_000 });
  } finally {
    cleanup();
    client.clear();
    vi.unstubAllGlobals();
  }
});

async function failQuery(key: readonly string[], notified = true) {
  await act(async () => {
    await expect(client.fetchQuery({
      queryKey: key,
      queryFn: async () => { throw failure; },
      meta: notified ? queryErrorNotification(title, 'opciones') : undefined,
    })).rejects.toThrow(failure.message);
  });
}

it('informa un error largo de refresco con un toast y conserva los datos sin abrir un modal', async () => {
  const key = keyFor('roles');
  client.setQueryData(key, ['Rol previo']);
  await failQuery(key);
  expect(await screen.findByText(title)).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(client.getQueryData(key)).toEqual(['Rol previo']);
});

it('no vuelve a mostrar avisos de la misma consulta hasta que una lectura correcta la recupere', async () => {
  const key = keyFor('roles');
  client.setQueryData(key, ['Rol previo']);
  await failQuery(key);
  await failQuery(key);
  await waitFor(() => expect(screen.getAllByText(title)).toHaveLength(1));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar notificación' }));
  await waitFor(() => expect(screen.queryByText(title)).toBeNull());
  await failQuery(key);
  expect(screen.queryByText(title)).toBeNull();
  await act(async () => { await client.fetchQuery({ queryKey: key, queryFn: async () => ['Rol actualizado'] }); });
  await failQuery(key);
  expect(await screen.findByText(title)).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('retira el aviso al recuperarse y permite informar un episodio posterior', async () => {
  const key = keyFor('roles');
  client.setQueryData(key, []);
  await failQuery(key);
  await screen.findByText(title);
  await act(async () => { await client.fetchQuery({ queryKey: key, queryFn: async () => ['Actualizado'] }); });
  await waitFor(() => expect(screen.queryByText(title)).toBeNull());
  await failQuery(key);
  expect(await screen.findByText(title)).toBeTruthy();
});

it('separa dos consultas con el mismo mensaje y el mismo identificador de notificación', async () => {
  client.setQueryData(keyFor('roles'), []);
  client.setQueryData(keyFor('grupos'), []);
  await failQuery(keyFor('roles'));
  await failQuery(keyFor('grupos'));
  await waitFor(() => expect(screen.getAllByText(title)).toHaveLength(2));
  expect(screen.queryByRole('dialog')).toBeNull();
});

it.each([null, false, 0, ''])('considera un resultado previo válido (%s) como refresco', async data => {
  const key = keyFor('dato');
  client.setQueryData(key, data);
  await failQuery(key);
  expect(await screen.findByText(title)).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(client.getQueryData(key)).toBe(data);
});

it('mantiene el diálogo para el error de carga inicial sin datos', async () => {
  await failQuery(keyFor('sin-datos'));
  expect(await screen.findByRole('dialog', { name: title })).toBeTruthy();
  expect(client.getQueryData(keyFor('sin-datos'))).toBeUndefined();
  fireEvent.click(screen.getByRole('button', { name: 'Entendido' }));
});

it('no agrega avisos a consultas que no solicitaron notificación', async () => {
  client.setQueryData(keyFor('sin-aviso'), []);
  await failQuery(keyFor('sin-aviso'), false);
  expect(screen.queryByText(title)).toBeNull();
  expect(screen.queryByRole('dialog')).toBeNull();
});
