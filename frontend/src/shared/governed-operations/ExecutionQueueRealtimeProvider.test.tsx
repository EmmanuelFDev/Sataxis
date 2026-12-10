// @vitest-environment jsdom
import { act, cleanup, render, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { ExecutionQueueRealtimeProvider } from './ExecutionQueueRealtimeProvider';
import { createGovernedRealtimeTabSync } from './governedRealtimeTabSync';
import { governedOperationArrayQueryMeta } from './governedOperationQuery';
import {
  governedOperationSummarySchema,
  type GovernedOperationSummary,
} from './governedOperationSchema';

const personId = '11111111-1111-4111-8111-111111111111';
const operationId = '22222222-2222-4222-8222-222222222222';

const channel = vi.hoisted(() => ({
  handlers: new Map<string, (payload: unknown) => void>(),
  reconnected: () => {},
  raw: vi.fn(),
}));
const realtimeState = vi.hoisted(() => ({
  leadership: 'leader' as 'leader' | 'waiting' | 'unsupported',
  focused: true,
}));
const broadcastChannels: FakeBroadcastChannel[] = [];

class FakeBroadcastChannel {
  onmessage: ((event: MessageEvent) => void) | null = null;
  constructor(readonly name: string) { broadcastChannels.push(this); }
  postMessage(value: unknown) {
    broadcastChannels
      .filter(candidate => candidate !== this && candidate.name === this.name)
      .forEach(candidate => candidate.onmessage?.({ data: value } as MessageEvent));
  }
  close() {
    const index = broadcastChannels.indexOf(this);
    if (index >= 0) broadcastChannels.splice(index, 1);
  }
}

vi.mock('@microsoft/signalr', () => ({
  LogLevel: { None: 6 },
  HubConnectionBuilder: class {
    withUrl() { return this; }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() {
      return {
        on: (name: string, callback: (payload: unknown) => void) => channel.handlers.set(name, callback),
        onclose: vi.fn(),
        onreconnecting: vi.fn(),
        onreconnected: (callback: () => void) => { channel.reconnected = callback; },
        start: vi.fn().mockResolvedValue(undefined),
        stop: vi.fn().mockResolvedValue(undefined),
      };
    }
  },
}));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({
  currentSysUser: { id: 'usuario-prueba' }, sessionExpired: false, loginEventId: 1,
}) }));
vi.mock('@/services/api', () => ({
  api: { raw: channel.raw },
  getApiBaseUrl: async () => 'http://localhost',
  getToken: () => 'token-prueba',
  notifyUnauthorized: vi.fn(),
}));
vi.mock('./useRealtimeSessionScope', () => ({
  useRealtimeSessionScope: () => 'sesion-prueba',
}));
vi.mock('./realtimeTabLeadership', () => ({
  createRealtimeTabLeadership: () => ({
    dispose: vi.fn(),
    getSnapshot: () => ({ state: realtimeState.leadership }),
    subscribe: () => () => undefined,
    recordGovernedConnection: vi.fn(),
    recordOperationalConnection: vi.fn(),
    recordReconciliation: vi.fn(),
  }),
}));
vi.mock('@/shared/query/browserQueryFocus', () => ({
  getBrowserFocusSnapshot: () => ({ focused: realtimeState.focused, sequence: 1 }),
  subscribeBrowserFocus: () => () => undefined,
}));

interface PersonRow {
  id: string;
  name: string;
  governedOperations: GovernedOperationSummary[];
}

function ActivePersonsQuery({ initial }: { initial: PersonRow[] }) {
  useQuery({
    queryKey: ['persons', 'table'],
    queryFn: async () => initial,
    initialData: initial,
    meta: governedOperationArrayQueryMeta<PersonRow>('Person'),
  });
  return <span>Personas</span>;
}

const clients: QueryClient[] = [];

it('conecta SignalR aunque el navegador no permita coordinar mediante Web Locks', async () => {
  realtimeState.leadership = 'unsupported';
  const client = new QueryClient(); clients.push(client);
  render(<QueryClientProvider client={client}><ExecutionQueueRealtimeProvider><span /></ExecutionQueueRealtimeProvider></QueryClientProvider>);
  await waitFor(() => expect(channel.handlers.has('governedOperationsDelta')).toBe(true));
});
afterEach(() => {
  cleanup();
  clients.splice(0).forEach(client => client.clear());
  channel.handlers.clear();
  channel.raw.mockReset();
  realtimeState.leadership = 'leader';
  realtimeState.focused = true;
  broadcastChannels.splice(0);
  localStorage.clear();
  sessionStorage.clear();
  vi.unstubAllGlobals();
});

it('aplica el delta canónico sólo sobre la fila visible afectada', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  const otherId = '33333333-3333-4333-8333-333333333333';
  const initial: PersonRow[] = [
    { id: personId, name: 'Afectada', governedOperations: [] },
    { id: otherId, name: 'Sin cambios', governedOperations: [] },
  ];
  client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: initial,
    meta: governedOperationArrayQueryMeta<PersonRow>('Person'),
  });
  channel.raw.mockResolvedValue([{
    entityId: personId,
    isDeleted: false,
    governedOperations: [],
  }]);

  render(
    <QueryClientProvider client={client}>
      <ExecutionQueueRealtimeProvider>
        <ActivePersonsQuery initial={initial} />
      </ExecutionQueueRealtimeProvider>
    </QueryClientProvider>,
  );
  await waitFor(() => expect(channel.handlers.has('governedOperationsDelta')).toBe(true));
  act(() => channel.handlers.get('governedOperationsDelta')?.({
    cursor: 1,
    changes: [{
      operationId,
      entityType: 'Person',
      entityId: personId,
      changeKind: 'OperationalState',
    }],
  }));

  await waitFor(() => expect(channel.raw).toHaveBeenCalledTimes(1));
  const current = client.getQueryData<PersonRow[]>(['persons', 'table']);
  expect(current).not.toBe(initial);
  expect(current?.[1]).toBe(initial[1]);
  expect(channel.raw).toHaveBeenCalledWith(
    '/api/governedoperations/Person/states',
    expect.objectContaining({ method: 'POST' }),
  );
  expect(channel.handlers.has('governedOperationsChanged')).toBe(false);
});

it('una reconexión invalida las superficies tipadas como recuperación excepcional', async () => {
  const client = new QueryClient();
  clients.push(client);
  const query = client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: [{ id: personId, name: 'Persona', governedOperations: [] }] satisfies PersonRow[],
    meta: governedOperationArrayQueryMeta<PersonRow>('Person'),
  });
  render(
    <QueryClientProvider client={client}>
      <ExecutionQueueRealtimeProvider><span /></ExecutionQueueRealtimeProvider>
    </QueryClientProvider>,
  );
  await waitFor(() => expect(channel.handlers.has('governedOperationsDelta')).toBe(true));
  act(() => channel.reconnected());
  await waitFor(() => expect(query.state.isInvalidated).toBe(true));
});

it('la pestaña visible resuelve un delta aunque todavía no haya recibido el liderazgo', async () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  realtimeState.leadership = 'waiting';
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  const initial: PersonRow[] = [{
    id: personId,
    name: 'Afectada',
    governedOperations: [],
  }];
  channel.raw.mockResolvedValue([{
    entityId: personId,
    isDeleted: false,
    governedOperations: [governedOperationSummarySchema.parse({
      taskId: operationId,
      entityType: 'Person',
      entityId: personId,
      status: 'Running',
      operationType: 'Update',
      operationLabel: 'Edición',
      blocksEntityOperations: true,
      jobType: 'PersonLifecycle',
      presentationState: 'Running',
      summary: 'Cambio en ejecución.',
      requestedAt: '2026-11-16T12:00:00Z',
      availableAt: '2026-11-16T12:00:00Z',
      isPending: true,
      isTerminal: false,
      applied: false,
      effectiveState: 'Pending',
      childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
    })],
  }]);

  render(
    <QueryClientProvider client={client}>
      <ExecutionQueueRealtimeProvider>
        <ActivePersonsQuery initial={initial} />
      </ExecutionQueueRealtimeProvider>
    </QueryClientProvider>,
  );

  await waitFor(() => expect(broadcastChannels.length).toBeGreaterThan(0));
  const socketOwner = createGovernedRealtimeTabSync('sesion-prueba');
  socketOwner.publish({
    cursor: 41,
    changes: [{
      operationId,
      entityType: 'Person',
      entityId: personId,
      changeKind: 'OperationalState',
    }],
  });

  await waitFor(() => expect(channel.raw).toHaveBeenCalledTimes(1));
  await waitFor(() => expect(
    client.getQueryData<PersonRow[]>(['persons', 'table'])?.[0].governedOperations[0]?.status,
  ).toBe('Running'));
  socketOwner.dispose();
});
