// @vitest-environment jsdom
import type { ReactNode } from 'react';
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import { usePersonAccountsTabQuery } from './usePersonAccountsTabQuery';

const network = vi.hoisted(() => ({ raw: vi.fn() }));
vi.mock('@/services/api', () => ({ api: { raw: network.raw } }));
vi.mock('../../api/personMainAccountRepository', () => ({
  getPersonMainAccount: vi.fn().mockRejectedValue(new Error('Sin Cuenta principal en esta prueba')),
}));

const personId = '11111111-1111-4111-8111-111111111111';
const otherPersonId = '22222222-2222-4222-8222-222222222222';
const clients: QueryClient[] = [];
let serverAllowsReuse = true;

beforeEach(() => {
  serverAllowsReuse = true;
  network.raw.mockImplementation(async (url: string) => url.endsWith('/accounts') ? [] : {
    items: [], expectedAccess: [], creationOperations: [], allowAccountReuseOnReplication: serverAllowsReuse,
  });
});
afterEach(() => { cleanup(); clients.forEach(client => client.clear()); clients.length = 0; vi.clearAllMocks(); });

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } } });
  clients.push(client);
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, wrapper };
}

it('relee Cuentas al cambiar la Persona aunque el snapshot anterior no conociera tareas ni vínculos', async () => {
  const { client, wrapper } = setup();
  const { result } = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
  await waitFor(() => expect(result.current.allowAccountReuseOnReplication).toBe(true));
  serverAllowsReuse = false;
  await act(async () => {
    await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [{
      entityType: 'Person', entityId: personId, changeKind: 'RowChanged',
    }] });
  });
  await waitFor(() => expect(result.current.allowAccountReuseOnReplication).toBe(false));
  expect(network.raw.mock.calls.filter(([url]) => String(url).endsWith('/applicationconnectoraccountrecipients'))).toHaveLength(2);
});

it('no vuelve a consultar las Cuentas por un movimiento de otra Persona', async () => {
  const { client, wrapper } = setup();
  const { result } = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
  await waitFor(() => expect(result.current.allowAccountReuseOnReplication).toBe(true));
  const calls = network.raw.mock.calls.length;
  await act(async () => {
    await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [{
      entityType: 'Person', entityId: otherPersonId, changeKind: 'RowChanged',
    }] });
  });
  expect(network.raw).toHaveBeenCalledTimes(calls);
});

it('reabre la pestaña con una lectura nueva aunque la caché siga dentro de los treinta segundos', async () => {
  const { wrapper } = setup();
  const first = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
  await waitFor(() => expect(first.result.current.allowAccountReuseOnReplication).toBe(true));
  first.unmount();
  serverAllowsReuse = false;
  const reopened = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
  await waitFor(() => expect(reopened.result.current.allowAccountReuseOnReplication).toBe(false));
  expect(network.raw.mock.calls.filter(([url]) => String(url).endsWith('/applicationconnectoraccountrecipients'))).toHaveLength(2);
});

it.each(['/accounts', '/applicationconnectoraccountrecipients'])(
  'informa el fallo de %s sin presentarlo como un snapshot vacío válido', async (endpoint) => {
    const { wrapper } = setup();
    network.raw.mockImplementation(async (url: string) => {
      if (url.endsWith(endpoint)) throw new Error('No se pudieron consultar las operaciones pendientes.');
      return url.endsWith('/accounts') ? [] : { items: [], expectedAccess: [], allowAccountReuseOnReplication: true };
    });
    const { result } = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
    await waitFor(() => expect(result.current.error?.message).toBe('No se pudieron consultar las operaciones pendientes.'));
    expect(result.current.allowAccountReuseOnReplication).toBe(false);
  },
);

it('conserva la última lectura al fallar un refresco y expone el error para bloquear las acciones', async () => {
  const { wrapper } = setup();
  const { result } = renderHook(() => usePersonAccountsTabQuery(personId), { wrapper });
  await waitFor(() => expect(result.current.allowAccountReuseOnReplication).toBe(true));
  network.raw.mockRejectedValue(new Error('No se pudo actualizar la Cuenta.'));
  await act(async () => { await result.current.refetch(); });
  expect(result.current.allowAccountReuseOnReplication).toBe(true);
  await waitFor(() => expect(result.current.error?.message).toBe('No se pudo actualizar la Cuenta.'));
});
