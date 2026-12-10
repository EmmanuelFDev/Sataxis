// @vitest-environment jsdom
import { afterEach, expect, it, vi } from 'vitest';
import { QueryClient } from '@tanstack/react-query';
import { createGovernedRealtimeTabSync } from './governedRealtimeTabSync';
import { applyGovernedOperationsResolution } from './governedOperationsRealtimeReconciler';
import { governedOperationArrayQueryMeta } from './governedOperationQuery';
import type { GovernedOperationSummary } from './governedOperationSchema';

const channels: FakeBroadcastChannel[] = [];

class FakeBroadcastChannel {
  onmessage: ((event: MessageEvent) => void) | null = null;
  constructor(readonly name: string) { channels.push(this); }
  postMessage(value: unknown) {
    channels
      .filter(channel => channel !== this && channel.name === this.name)
      .forEach(channel => channel.onmessage?.({ data: value } as MessageEvent));
  }
  close() {
    const index = channels.indexOf(this);
    if (index >= 0) channels.splice(index, 1);
  }
}

afterEach(() => {
  channels.splice(0);
  localStorage.clear();
  sessionStorage.clear();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const firstStream = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const secondStream = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';
const streamChange = { operationId: '44444444-4444-4444-8444-444444444444',
  entityType: 'Person' as const, entityId: '11111111-1111-4111-8111-111111111111', changeKind: 'OperationalState' as const };

it('acepta el cursor reiniciado de otra instancia de API y rechaza resoluciones de la anterior', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const leader = createGovernedRealtimeTabSync('reinicio');
  const secondary = createGovernedRealtimeTabSync('reinicio');
  const recovery = vi.fn(); const received = vi.fn();
  secondary.subscribeRecovery(recovery); secondary.subscribeResolution(received);
  leader.publish({ streamId: firstStream, cursor: 90, changes: [streamChange] });
  secondary.consumePending();
  leader.publish({ streamId: secondStream, cursor: 1, changes: [streamChange] });
  expect(recovery).toHaveBeenCalledTimes(1);
  expect(secondary.consumePending()).toEqual({ streamId: secondStream, cursor: 1, changes: [streamChange] });
  leader.publishResolution({ streamId: firstStream, cursor: 91, changes: [streamChange],
    states: [{ resourceType: 'Person', values: [{ entityId: streamChange.entityId, isDeleted: false, governedOperations: [] }] }], records: [] });
  expect(received).not.toHaveBeenCalled();
  leader.dispose(); secondary.dispose();
});

it('conserva deltas en memoria cuando el almacenamiento local rechaza la escritura', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const leader = createGovernedRealtimeTabSync('sin-almacenamiento');
  const secondary = createGovernedRealtimeTabSync('sin-almacenamiento');
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('Almacenamiento no disponible'); });
  leader.publish({ cursor: 1, changes: [streamChange] });
  expect(secondary.consumePending()).toEqual({ cursor: 1, changes: [streamChange] });
  leader.dispose(); secondary.dispose();
});

it('recibe el aviso de almacenamiento cuando BroadcastChannel no está disponible', () => {
  vi.stubGlobal('BroadcastChannel', undefined);
  const leader = createGovernedRealtimeTabSync('sin-broadcast');
  const secondary = createGovernedRealtimeTabSync('sin-broadcast');
  const notified = vi.fn(); secondary.subscribe(notified);
  leader.publish({ cursor: 1, changes: [streamChange] });
  const key = 'sataxis:governed-realtime:sin-broadcast';
  window.dispatchEvent(new StorageEvent('storage', { key, newValue: localStorage.getItem(key) }));
  expect(notified).toHaveBeenCalledTimes(1);
  expect(secondary.consumePending()?.changes).toEqual([streamChange]);
  leader.dispose(); secondary.dispose();
});

it('una resolución parcial no consume las otras entidades del mismo cursor', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const leader = createGovernedRealtimeTabSync('parcial');
  const secondary = createGovernedRealtimeTabSync('parcial');
  const other = { ...streamChange, entityId: '22222222-2222-4222-8222-222222222222' };
  leader.publish({ cursor: 1, changes: [streamChange, other] });
  leader.publishResolution({ cursor: 1, changes: [streamChange],
    states: [{ resourceType: 'Person', values: [{ entityId: streamChange.entityId, isDeleted: false, governedOperations: [] }] }], records: [] });
  expect(secondary.consumePending()?.changes).toEqual([other]);
  leader.dispose(); secondary.dispose();
});

it('la pestaña inactiva acumula el delta y lo consume sólo al recuperar liderazgo', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  vi.stubGlobal('crypto', { randomUUID: vi.fn()
    .mockReturnValueOnce('evento-1')
    .mockReturnValueOnce('evento-2') });
  const leader = createGovernedRealtimeTabSync('sesion');
  const inactive = createGovernedRealtimeTabSync('sesion');
  const notified = vi.fn();
  inactive.subscribe(notified);

  leader.publish({ cursor: 7, changes: [{
    operationId: '44444444-4444-4444-8444-444444444444',
    entityType: 'Person',
    entityId: '11111111-1111-4111-8111-111111111111',
    changeKind: 'OperationalState',
  }] });

  expect(notified).toHaveBeenCalledTimes(1);
  expect(inactive.consumePending()).toEqual({ cursor: 7, changes: [{
    operationId: '44444444-4444-4444-8444-444444444444',
    entityType: 'Person',
    entityId: '11111111-1111-4111-8111-111111111111',
    changeKind: 'OperationalState',
  }] });
  expect(inactive.consumePending()).toBeNull();
  expect(leader.consumePending()).toBeNull();

  leader.dispose();
  inactive.dispose();
});

it('comparte la resolución autoritativa sin que la segunda pestaña consulte', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const leader = createGovernedRealtimeTabSync('sesion');
  const secondary = createGovernedRealtimeTabSync('sesion');
  const received = vi.fn();
  secondary.subscribeResolution(received);
  const resolution = {
    cursor: 7,
    changes: [{
      operationId: '44444444-4444-4444-8444-444444444444',
      entityType: 'Person' as const,
      entityId: '11111111-1111-4111-8111-111111111111',
      changeKind: 'OperationalState' as const,
    }],
    states: [{ resourceType: 'Person' as const, values: [{
      entityId: '11111111-1111-4111-8111-111111111111',
      isDeleted: false,
      governedOperations: [],
    }] }],
    records: [],
  };

  leader.publishResolution(resolution);

  expect(received).toHaveBeenCalledOnce();
  expect(received).toHaveBeenCalledWith(resolution);
  leader.dispose();
  secondary.dispose();
});

it('no vuelve a reconciliar un delta que otra pestaña ya resolvió', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  vi.stubGlobal('crypto', { randomUUID: vi.fn()
    .mockReturnValueOnce('evento-resuelto-8')
    .mockReturnValueOnce('resolucion-8')
    .mockReturnValueOnce('evento-resuelto-9') });
  const leader = createGovernedRealtimeTabSync('sesion');
  const secondary = createGovernedRealtimeTabSync('sesion');
  const change = {
    operationId: '44444444-4444-4444-8444-444444444444',
    entityType: 'Person' as const,
    entityId: '11111111-1111-4111-8111-111111111111',
    changeKind: 'OperationalState' as const,
  };

  leader.publish({ cursor: 8, changes: [change] });
  leader.publishResolution({
    cursor: 8,
    changes: [change],
    states: [{ resourceType: 'Person', values: [{
      entityId: change.entityId,
      isDeleted: false,
      governedOperations: [],
    }] }],
    records: [],
  });

  expect(secondary.consumePending()).toBeNull();

  leader.publish({ cursor: 9, changes: [change] });
  expect(secondary.consumePending()).toEqual({ cursor: 9, changes: [change] });
  leader.dispose();
  secondary.dispose();
});

it('recupera una resolución persistida si la pestaña recrea su canal', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  vi.stubGlobal('crypto', { randomUUID: vi.fn().mockReturnValue('resolucion-persistida') });
  const leader = createGovernedRealtimeTabSync('sesion');
  const change = {
    operationId: '44444444-4444-4444-8444-444444444444',
    entityType: 'Person' as const,
    entityId: '11111111-1111-4111-8111-111111111111',
    changeKind: 'OperationalState' as const,
  };
  leader.publishResolution({
    cursor: 12,
    changes: [change],
    states: [{ resourceType: 'Person', values: [{
      entityId: change.entityId,
      isDeleted: false,
      governedOperations: [],
    }] }],
    records: [],
  });

  const recreated = createGovernedRealtimeTabSync('sesion');
  const received = vi.fn();
  recreated.subscribeResolution(received);

  expect(received).toHaveBeenCalledOnce();
  expect(received.mock.calls[0][0]).toEqual(expect.objectContaining({ cursor: 12 }));
  leader.dispose();
  recreated.dispose();
});

it('propaga en orden reintento, ejecución y finalización a otra caché', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  vi.stubGlobal('crypto', { randomUUID: vi.fn()
    .mockReturnValueOnce('resolucion-reintento')
    .mockReturnValueOnce('resolucion-ejecucion')
    .mockReturnValueOnce('resolucion-final') });
  const leader = createGovernedRealtimeTabSync('sesion');
  const secondary = createGovernedRealtimeTabSync('sesion');
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const entityId = '11111111-1111-4111-8111-111111111111';
  const operationId = '44444444-4444-4444-8444-444444444444';
  client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: [{ id: entityId, governedOperations: [] }],
    meta: governedOperationArrayQueryMeta<{ id: string; governedOperations: GovernedOperationSummary[] }>('Person'),
  });
  secondary.subscribeResolution(resolution => applyGovernedOperationsResolution(client, resolution));
  const change = {
    operationId,
    entityType: 'Person' as const,
    entityId,
    changeKind: 'OperationalState' as const,
  };
  const operation = (status: string) => ({
    taskId: operationId,
    status,
    operationType: 'Update',
    operationLabel: 'Edición',
    blocksEntityOperations: true,
  } as GovernedOperationSummary);
  const publish = (cursor: number, governedOperations: GovernedOperationSummary[]) => leader.publishResolution({
    cursor,
    changes: [change],
    states: [{ resourceType: 'Person', values: [{
      entityId,
      isDeleted: false,
      governedOperations,
    }] }],
    records: [],
  });
  const operations = () => client.getQueryData<Array<{
    id: string;
    governedOperations: GovernedOperationSummary[];
  }>>(['persons', 'table'])?.[0].governedOperations;

  publish(20, [operation('Retry')]);
  expect(operations()?.[0].status).toBe('Retry');
  publish(21, [operation('Running')]);
  expect(operations()?.[0].status).toBe('Running');
  publish(22, []);
  expect(operations()).toEqual([]);

  client.clear();
  leader.dispose();
  secondary.dispose();
});

it('reproduce todas las resoluciones pendientes si una pestaña estuvo suspendida', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const leader = createGovernedRealtimeTabSync('sesion');
  const entityId = '11111111-1111-4111-8111-111111111111';
  const operationId = '44444444-4444-4444-8444-444444444444';
  const change = {
    operationId,
    entityType: 'Person' as const,
    entityId,
    changeKind: 'OperationalState' as const,
  };
  const resolution = (cursor: number, status: string) => ({
    cursor,
    changes: [change],
    states: [{ resourceType: 'Person' as const, values: [{
      entityId,
      isDeleted: false,
      governedOperations: status ? [{ taskId: operationId, status } as GovernedOperationSummary] : [],
    }] }],
    records: [],
  });
  leader.publishResolution(resolution(30, 'Retry'));
  leader.publishResolution(resolution(31, 'Running'));
  leader.publishResolution(resolution(32, ''));

  const resumed = createGovernedRealtimeTabSync('sesion');
  const received = vi.fn();
  resumed.subscribeResolution(received);

  expect(received.mock.calls.map(call => call[0].cursor)).toEqual([30, 31, 32]);
  leader.dispose();
  resumed.dispose();
});

it('ignora una resolución vieja que llega después para la misma entidad', () => {
  vi.stubGlobal('BroadcastChannel', FakeBroadcastChannel);
  const newest = createGovernedRealtimeTabSync('sesion');
  const stale = createGovernedRealtimeTabSync('sesion');
  const secondary = createGovernedRealtimeTabSync('sesion');
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const entityId = '11111111-1111-4111-8111-111111111111';
  const operationId = '44444444-4444-4444-8444-444444444444';
  client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: [{ id: entityId, governedOperations: [] }],
    meta: governedOperationArrayQueryMeta<{ id: string; governedOperations: GovernedOperationSummary[] }>('Person'),
  });
  secondary.subscribeResolution(resolution => applyGovernedOperationsResolution(client, resolution));
  const publish = (sync: ReturnType<typeof createGovernedRealtimeTabSync>, cursor: number, status: string) =>
    sync.publishResolution({
      cursor,
      changes: [{ operationId, entityType: 'Person', entityId, changeKind: 'OperationalState' }],
      states: [{ resourceType: 'Person', values: [{
        entityId,
        isDeleted: false,
        governedOperations: [{
          taskId: operationId,
          status,
          blocksEntityOperations: true,
        } as GovernedOperationSummary],
      }] }],
      records: [],
    });

  publish(newest, 41, 'Running');
  publish(stale, 40, 'Retry');

  expect(client.getQueryData<Array<{ governedOperations: GovernedOperationSummary[] }>>(
    ['persons', 'table'],
  )?.[0].governedOperations[0]?.status).toBe('Running');
  client.clear();
  newest.dispose();
  stale.dispose();
  secondary.dispose();
});
