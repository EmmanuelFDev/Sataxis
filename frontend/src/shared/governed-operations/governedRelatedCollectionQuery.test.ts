import { QueryClient, QueryObserver } from '@tanstack/react-query';
import { expect, it, vi } from 'vitest';
import { governedRelatedCollectionQueryMeta } from './governedOperationQuery';
import { applyGovernedOperationsResolution, reconcileGovernedOperationsDelta } from './governedOperationsRealtimeReconciler';

const personId = '11111111-1111-4111-8111-111111111111';
const otherId = '22222222-2222-4222-8222-222222222222';
const change = {
  entityType: 'Person' as const,
  entityId: personId,
  changeKind: 'ListComposition' as const,
};

it.each(['RowChanged', 'ListComposition'] as const)(
  'la resolución compartida actualiza sólo la colección de su Persona (%s)', async changeKind => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
    const read = vi.fn().mockResolvedValue([{ id: 'relacion-nueva' }]);
    const otherRead = vi.fn().mockResolvedValue([]);
    const observer = new QueryObserver(client, {
      queryKey: ['cuentas', personId], queryFn: read, initialData: [],
      meta: governedRelatedCollectionQueryMeta('Person', personId),
    });
    const otherObserver = new QueryObserver(client, {
      queryKey: ['cuentas', otherId], queryFn: otherRead, initialData: [],
      meta: governedRelatedCollectionQueryMeta('Person', otherId),
    });
    const unsubscribe = observer.subscribe(() => {});
    const unsubscribeOther = otherObserver.subscribe(() => {});
    try {
      applyGovernedOperationsResolution(client, {
        cursor: 3, changes: [{ ...change, changeKind }],
        states: [{ resourceType: 'Person', values: [] }], records: [],
      }, { activeOnly: true });
      await vi.waitFor(() => expect(client.getQueryData(['cuentas', personId])).toEqual([{ id: 'relacion-nueva' }]));
      expect(read).toHaveBeenCalledTimes(1);
      expect(otherRead).not.toHaveBeenCalled();
      expect(client.getQueryData(['cuentas', personId])).toEqual([{ id: 'relacion-nueva' }]);
    } finally { unsubscribe(); unsubscribeOther(); client.clear(); }
  },
);

it.each(['puestos', 'roles adicionales', 'agile', 'cuentas'])(
  'actualiza %s vacíos al terminar una operación sobre la Persona, sin consultar otra Persona', async kind => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
    const read = vi.fn().mockResolvedValue([{ id: 'relacion-nueva' }]);
    const otherRead = vi.fn().mockResolvedValue([]);
    const observer = new QueryObserver(client, {
      queryKey: [kind, personId], queryFn: read, initialData: [],
      meta: governedRelatedCollectionQueryMeta('Person', personId),
    });
    const otherObserver = new QueryObserver(client, {
      queryKey: [kind, otherId], queryFn: otherRead, initialData: [],
      meta: governedRelatedCollectionQueryMeta('Person', otherId),
    });
    const unsubscribe = observer.subscribe(() => {});
    const unsubscribeOther = otherObserver.subscribe(() => {});
    try {
      await reconcileGovernedOperationsDelta(client, {
        cursor: 0, changes: [{ ...change, changeKind: 'OperationalState' }],
      }, { activeOnly: true });
      expect(read).not.toHaveBeenCalled();
      await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [change] }, { activeOnly: true });
      expect(read).toHaveBeenCalledTimes(1);
      expect(otherRead).not.toHaveBeenCalled();
      expect(client.getQueryData([kind, personId])).toEqual([{ id: 'relacion-nueva' }]);
    } finally { unsubscribe(); unsubscribeOther(); client.clear(); }
  },
);

it('conserva la recuperación diferida de una lista vacía y no modifica el borrador de la ficha', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } });
  const read = vi.fn().mockResolvedValue([{ id: 'asignacion' }]);
  const observer = new QueryObserver(client, {
    queryKey: ['puestos', personId], queryFn: read, initialData: [],
    meta: governedRelatedCollectionQueryMeta('Person', personId),
  });
  const draft = { name: 'Borrador sin guardar', rowVersion: 'version-original' };
  client.setQueryData(['borrador', personId], draft);
  const unsubscribe = observer.subscribe(() => {});
  const deferred = vi.fn();
  try {
    await reconcileGovernedOperationsDelta(client, { cursor: 2, changes: [change] },
      { activeOnly: true, deferAll: true, onDeferred: deferred });
    expect(read).not.toHaveBeenCalled();
    expect(deferred).toHaveBeenCalledTimes(1);
    await reconcileGovernedOperationsDelta(client, { cursor: 2, changes: [change] }, { activeOnly: true });
    expect(read).toHaveBeenCalledTimes(1);
    expect(client.getQueryData(['borrador', personId])).toBe(draft);
  } finally { unsubscribe(); client.clear(); }
});
