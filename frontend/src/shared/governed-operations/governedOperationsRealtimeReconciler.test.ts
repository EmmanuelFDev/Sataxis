import { QueryClient, QueryObserver } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { api, type PagedResult } from '@/services/api';
import {
  governedOperationArrayQueryMeta,
  governedOperationItemQueryMeta,
  governedOperationRefreshQueryMeta,
  governedOperationDependencyRefreshQueryMeta,
  governedOperationPagedQueryMeta,
} from './governedOperationQuery';
import {
  applyGovernedOperationsResolution,
  reconcileGovernedOperationsDelta,
} from './governedOperationsRealtimeReconciler';
import { governedOperationSummarySchema, type GovernedOperationSummary } from './governedOperationSchema';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

interface GovernedRow {
  id: string;
  name: string;
  status?: 'Active' | 'Inactive';
  governedOperations: GovernedOperationSummary[];
}

const personId = '11111111-1111-4111-8111-111111111111';
const otherPersonId = '22222222-2222-4222-8222-222222222222';
const positionId = '33333333-3333-4333-8333-333333333333';
const operationId = '44444444-4444-4444-8444-444444444444';

function runningOperation(entityType: string, operationType: string, operationLabel: string): GovernedOperationSummary {
  return governedOperationSummarySchema.parse({ taskId: operationId, entityType, entityId: personId,
    status: 'Running', operationType, operationLabel, jobType: 'PersonLifecycle', presentationState: 'Running',
    summary: 'Cambio en ejecución', requestedAt: '2026-12-03T00:00:00Z', availableAt: '2026-12-03T00:00:00Z',
    isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 } });
}

function state(entityId: string) {
  return { entityId, isDeleted: false, governedOperations: [] };
}

function clientWithRows(rows: GovernedRow[]) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: rows,
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person'),
  });
  return client;
}

afterEach(() => vi.restoreAllMocks());

it.each(['delta', 'resolución compartida'] as const)('%s recupera el acceso esperado del scope organizativo ante cambios de Persona', async origin => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const page = { items: [{ id: positionId, name: 'Acceso nuevo' }], total: 1, page: 1, pageSize: 20 };
  const read = vi.fn(async () => page);
  const observer = new QueryObserver(client, {
    queryKey: [...DOMAIN_QUERIES.technicalRoles.keys.organizationScopeTable, 'organizationUnit', positionId],
    queryFn: read, initialData: { ...page, items: [], total: 0 }, staleTime: Infinity,
  });
  const stop = observer.subscribe(() => {});
  const changes = [{ entityType: 'Person' as const, entityId: personId, changeKind: 'OperationalState' as const }];
  if (origin === 'delta') await reconcileGovernedOperationsDelta(client, { cursor: 1, changes }, { activeOnly: true });
  else applyGovernedOperationsResolution(client, { cursor: 1, changes,
    states: [{ resourceType: 'Person', values: [state(personId)] }], records: [] });
  await vi.waitFor(() => expect(observer.getCurrentResult().data?.total).toBe(1));
  expect(observer.getCurrentResult().data?.items).toEqual(page.items);
  expect(read).toHaveBeenCalledTimes(1);
  stop(); client.clear();
});

it('revalida un evento recibido antes de terminar la primera lectura sin interrumpirla', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  let finishPrevious!: (value: GovernedRow) => void;
  const previous: GovernedRow = { id: personId, name: 'Anterior', governedOperations: [] };
  const read = vi.fn().mockImplementationOnce(() => new Promise<GovernedRow>(resolve => { finishPrevious = resolve; }))
    .mockResolvedValue({ ...previous, name: 'Actualizada' });
  const observer = new QueryObserver<GovernedRow>(client, { queryKey: ['persons', 'item', personId], queryFn: read,
    meta: governedOperationItemQueryMeta<GovernedRow>('Person') });
  const stop = observer.subscribe(() => {});
  await vi.waitFor(() => expect(read).toHaveBeenCalledTimes(1));
  await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
    { entityType: 'Person', entityId: personId, changeKind: 'OperationalState' },
  ] });
  expect(read).toHaveBeenCalledTimes(1);
  finishPrevious(previous);
  await vi.waitFor(() => expect(observer.getCurrentResult().data?.name).toBe('Actualizada'));
  expect(read).toHaveBeenCalledTimes(2);
  stop(); client.clear();
});

it.each(['delta', 'resolución compartida'] as const)('%s impide que una respuesta HTTP anterior restaure el estado viejo', async origin => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const previous: GovernedRow = { id: personId, name: 'Anterior', governedOperations: [] };
  const current: GovernedRow = { ...previous, name: 'Actualizada' };
  let finishPrevious!: (value: GovernedRow) => void;
  const read = vi.fn().mockImplementationOnce(() => new Promise<GovernedRow>(resolve => { finishPrevious = resolve; }))
    .mockResolvedValue(current);
  const observer = new QueryObserver(client, { queryKey: ['persons', 'item', personId],
    initialData: previous, staleTime: Infinity, queryFn: read,
    meta: governedOperationItemQueryMeta<GovernedRow>('Person') });
  const stop = observer.subscribe(() => {});
  const oldRequest = observer.refetch();
  await vi.waitFor(() => expect(read).toHaveBeenCalledTimes(1));
  const changes = [{ entityType: 'Person' as const, entityId: personId, changeKind: 'OperationalState' as const }];
  if (origin === 'delta') {
    vi.spyOn(api, 'raw').mockResolvedValue([state(personId)]);
    await reconcileGovernedOperationsDelta(client, { cursor: 1, changes });
  } else {
    applyGovernedOperationsResolution(client, { cursor: 1, changes,
      states: [{ resourceType: 'Person', values: [state(personId)] }], records: [] });
  }
  await vi.waitFor(() => expect(observer.getCurrentResult().data?.name).toBe('Actualizada'));
  finishPrevious(previous);
  await oldRequest;
  expect(observer.getCurrentResult().data?.name).toBe('Actualizada');
  expect(read).toHaveBeenCalledTimes(2);
  stop(); client.clear();
});

it('una proyección agregada vacía se recupera cuando cambia su dependencia', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const read = vi.fn(async () => ({ total: 1 }));
  const observer = new QueryObserver(client, {
    queryKey: ['organization-tree', 'counts'], queryFn: read,
    initialData: { total: 0 }, staleTime: Infinity,
    meta: governedOperationDependencyRefreshQueryMeta('Person'),
  });
  const stop = observer.subscribe(() => {});
  await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
    { entityType: 'Person', entityId: personId, changeKind: 'RowChanged' },
  ] });
  expect(read).toHaveBeenCalledTimes(1);
  expect(observer.getCurrentResult().data?.total).toBe(1);
  stop(); client.clear();
});

it('una resolución de otra pestaña también refresca el detalle que requiere lectura propia', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const read = vi.fn(async () => ({ id: personId, name: 'Actualizada', governedOperations: [] }));
  const observer = new QueryObserver(client, {
    queryKey: ['person-detail', personId], queryFn: read,
    initialData: { id: personId, name: 'Anterior', governedOperations: [] }, staleTime: Infinity,
    meta: governedOperationRefreshQueryMeta<GovernedRow, GovernedRow>(['Person'], data => [data], 'item'),
  });
  const stop = observer.subscribe(() => {});
  applyGovernedOperationsResolution(client, { cursor: 1,
    changes: [{ entityType: 'Person', entityId: personId, changeKind: 'RowChanged' }],
    states: [{ resourceType: 'Person', values: [state(personId)] }], records: [],
  });
  await vi.waitFor(() => expect(observer.getCurrentResult().data?.name).toBe('Actualizada'));
  expect(read).toHaveBeenCalledTimes(1);
  stop(); client.clear();
});

it('una resolución compartida difiere la lectura del detalle sin foco', () => {
  const client = new QueryClient();
  const read = vi.fn(); const deferred = vi.fn();
  client.getQueryCache().build(client, { queryKey: ['person-detail', personId], queryFn: read,
    initialData: { id: personId }, meta: governedOperationRefreshQueryMeta<{ id: string }, { id: string }>(['Person'], data => [data], 'item') });
  applyGovernedOperationsResolution(client, { cursor: 1,
    changes: [{ entityType: 'Person', entityId: personId, changeKind: 'RowChanged' }],
    states: [{ resourceType: 'Person', values: [state(personId)] }], records: [],
  }, { deferAll: true, onDeferred: deferred });
  expect(read).not.toHaveBeenCalled();
  expect(deferred).toHaveBeenCalledWith(expect.any(String), expect.objectContaining({ entityId: personId }), 1);
  client.clear();
});

it('un cambio ajeno a la página visible no consulta ni modifica la caché', async () => {
  const rows: GovernedRow[] = [{ id: personId, name: 'Visible', governedOperations: [] }];
  const client = clientWithRows(rows);
  const request = vi.spyOn(api, 'raw');

  await reconcileGovernedOperationsDelta(client, {
    cursor: 1,
    changes: [{
      operationId,
      entityType: 'Person',
      entityId: otherPersonId,
      changeKind: 'OperationalState',
    }],
  });

  expect(request).not.toHaveBeenCalled();
  expect(client.getQueryData(['persons', 'table'])).toBe(rows);
});

it('agrupa por recurso y sustituye únicamente las filas visibles afectadas', async () => {
  const rows: GovernedRow[] = [
    { id: personId, name: 'Primera', governedOperations: [] },
    { id: otherPersonId, name: 'Segunda', governedOperations: [] },
    { id: positionId, name: 'No afectada', governedOperations: [] },
  ];
  const client = clientWithRows(rows);
  const request = vi.spyOn(api, 'raw').mockResolvedValue([
    state(personId),
    state(otherPersonId),
  ]);

  await reconcileGovernedOperationsDelta(client, {
    cursor: 2,
    changes: [personId, otherPersonId].map(entityId => ({
      operationId,
      entityType: 'Person' as const,
      entityId,
      changeKind: 'OperationalState' as const,
    })),
  });

  expect(request).toHaveBeenCalledTimes(1);
  expect(JSON.parse(String(request.mock.calls[0][1]?.body)).ids).toEqual([personId, otherPersonId]);
  const current = client.getQueryData<GovernedRow[]>(['persons', 'table']);
  expect(current?.[0]).not.toBe(rows[0]);
  expect(current?.[1]).not.toBe(rows[1]);
  expect(current?.[2]).toBe(rows[2]);
});

it('un cambio de fila recupera filtro, orden y total aunque la entidad todavía no esté en la página', async () => {
  const newlyMatchingId = '55555555-5555-4555-8555-555555555555';
  const serverPage: PagedResult<GovernedRow> = { items: [
    { id: newlyMatchingId, name: 'Primera', governedOperations: [] },
    { id: personId, name: 'Segunda', governedOperations: [] },
  ], total: 3, page: 1, pageSize: 2 };
  const loadPage = vi.fn(async () => serverPage);
  const loadRows = vi.fn(async (): Promise<GovernedRow[]> => []);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const observer = new QueryObserver(client, {
    queryKey: ['persons', 'table'], queryFn: loadPage, staleTime: Infinity,
    initialData: { items: [{ id: personId, name: 'Anterior', governedOperations: [] }], total: 1, page: 1, pageSize: 2 },
    meta: governedOperationPagedQueryMeta<GovernedRow>('Person', loadRows),
  });
  const stop = observer.subscribe(() => {});

  await reconcileGovernedOperationsDelta(client, {
    cursor: 3,
    changes: [{ operationId, entityType: 'Person', entityId: newlyMatchingId, changeKind: 'RowChanged' }],
  });

  expect(loadRows).not.toHaveBeenCalled();
  expect(loadPage).toHaveBeenCalledTimes(1);
  expect(observer.getCurrentResult().data).toEqual(serverPage);
  stop(); client.clear();
});

it('un cambio de estado recalcula la página filtrada aunque exista un lector puntual por id', async () => {
  const replacementId = '55555555-5555-4555-8555-555555555555';
  const serverPage: PagedResult<GovernedRow> = {
    items: [{ id: replacementId, name: 'Siguiente activa', status: 'Active', governedOperations: [] }],
    total: 1,
    page: 1,
    pageSize: 1,
  };
  const loadPage = vi.fn(async () => serverPage);
  const loadRows = vi.fn(async (): Promise<GovernedRow[]> => [{
    id: personId,
    name: 'Ya no pertenece al filtro',
    status: 'Inactive',
    governedOperations: [],
  }]);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const observer = new QueryObserver(client, {
    queryKey: ['persons', 'table', { status: 'Active' }],
    queryFn: loadPage,
    staleTime: Infinity,
    initialData: {
      items: [{ id: personId, name: 'Activa', status: 'Active', governedOperations: [] }],
      total: 2,
      page: 1,
      pageSize: 1,
    } satisfies PagedResult<GovernedRow>,
    meta: governedOperationPagedQueryMeta<GovernedRow>('Person', loadRows),
  });
  const stop = observer.subscribe(() => {});

  await reconcileGovernedOperationsDelta(client, {
    cursor: 13,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'RowChanged' }],
  }, { activeOnly: true });

  expect(loadRows).not.toHaveBeenCalled();
  expect(loadPage).toHaveBeenCalledTimes(1);
  expect(observer.getCurrentResult().data).toEqual(serverPage);
  stop(); client.clear();
});

it('proyecta un cambio de relación sobre la fila padre y comparte el registro autoritativo', async () => {
  const relationOperation = runningOperation('PersonOrganizationalAssignment', 'Update', 'Asignación principal');
  const rows: GovernedRow[] = [{
    id: personId,
    name: 'Responsable',
    governedOperations: [relationOperation],
  }];
  const loadRows = vi.fn(async () => ([{
    id: personId,
    name: 'Cajero',
    governedOperations: [relationOperation],
  }] satisfies GovernedRow[]));
  const changeTypes = ['Person', 'PersonOrganizationalAssignment'] as const;
  const primary = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  primary.getQueryCache().build(primary, {
    queryKey: ['persons', 'table'],
    initialData: rows,
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person', loadRows, changeTypes),
  });
  vi.spyOn(api, 'raw').mockResolvedValue([state(personId)]);

  const resolution = await reconcileGovernedOperationsDelta(primary, {
    cursor: 11,
    changes: [{
      operationId,
      entityType: 'PersonOrganizationalAssignment',
      entityId: positionId,
      changeKind: 'RowChanged',
    }],
  });

  expect(loadRows).toHaveBeenCalledWith([personId]);
  expect(primary.getQueryData<GovernedRow[]>(['persons', 'table'])?.[0].name).toBe('Cajero');
  expect(resolution.records).toEqual([expect.objectContaining({
    resourceType: 'Person',
    values: [expect.objectContaining({ id: personId, name: 'Cajero' })],
  })]);

  const secondary = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  secondary.getQueryCache().build(secondary, {
    queryKey: ['persons', 'table'],
    initialData: rows,
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person', loadRows, changeTypes),
  });
  applyGovernedOperationsResolution(secondary, resolution);
  expect(secondary.getQueryData<GovernedRow[]>(['persons', 'table'])?.[0].name).toBe('Cajero');
  secondary.clear();
  primary.clear();
});

it('proyecta una composición de relación sobre la fila padre sin invalidar su página', async () => {
  const relationOperation = runningOperation('PersonOrganizationalAssignment', 'AssignRelation', 'Asignación principal');
  const loadRows = vi.fn(async () => ([{
    id: personId,
    name: 'Cajero',
    governedOperations: [relationOperation],
  }] satisfies GovernedRow[]));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const query = client.getQueryCache().build(client, {
    queryKey: ['persons', 'table'],
    initialData: [{ id: personId, name: 'Responsable', governedOperations: [relationOperation] }],
    meta: governedOperationArrayQueryMeta<GovernedRow>(
      'Person',
      loadRows,
      ['Person', 'PersonOrganizationalAssignment'],
    ),
  });
  vi.spyOn(api, 'raw').mockResolvedValue([state(personId)]);

  await reconcileGovernedOperationsDelta(client, {
    cursor: 12,
    changes: [{
      operationId,
      entityType: 'PersonOrganizationalAssignment',
      entityId: positionId,
      changeKind: 'ListComposition',
    }],
  });

  expect(loadRows).toHaveBeenCalledWith([personId]);
  expect(client.getQueryData<GovernedRow[]>(['persons', 'table'])?.[0].name).toBe('Cajero');
  expect(query.state.isInvalidated).toBe(false);
  client.clear();
});

it('hace una lectura autoritativa por cada tipo de recurso afectado', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  client.getQueryCache().build(client, {
    queryKey: ['positions', 'table'],
    initialData: [{ id: positionId, name: 'Puesto', governedOperations: [] }] satisfies GovernedRow[],
    meta: governedOperationArrayQueryMeta<GovernedRow>('Position'),
  });
  const request = vi.spyOn(api, 'raw').mockImplementation(async path => (
    String(path).includes('/Person/') ? [state(personId)] : [state(positionId)]
  ));

  await reconcileGovernedOperationsDelta(client, {
    cursor: 3,
    changes: [
      { operationId, entityType: 'Person', entityId: personId, changeKind: 'OperationalState' },
      { operationId, entityType: 'Position', entityId: positionId, changeKind: 'OperationalState' },
    ],
  });

  expect(request).toHaveBeenCalledTimes(2);
  expect(request.mock.calls.map(call => call[0])).toEqual(expect.arrayContaining([
    '/api/governedoperations/Person/states',
    '/api/governedoperations/Position/states',
  ]));
});

it('un cambio de composición invalida la colección y la ficha individual afectada', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const item = client.getQueryCache().build(client, {
    queryKey: ['persons', 'item', personId],
    initialData: { id: personId, name: 'Persona', governedOperations: [] } satisfies GovernedRow,
    meta: governedOperationItemQueryMeta<GovernedRow>('Person'),
  });
  const collection = client.getQueryCache().find({ queryKey: ['persons', 'table'], exact: true });

  await reconcileGovernedOperationsDelta(client, {
    cursor: 4,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'ListComposition' }],
  });

  expect(collection?.state.isInvalidated).toBe(true);
  expect(item.state.isInvalidated).toBe(true);
});

it('si falla la lectura autoritativa, invalida sólo la consulta que contenía la entidad', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const unrelated = client.getQueryCache().build(client, {
    queryKey: ['positions', 'table'],
    initialData: [{ id: positionId, name: 'Puesto', governedOperations: [] }] satisfies GovernedRow[],
    meta: governedOperationArrayQueryMeta<GovernedRow>('Position'),
  });
  vi.spyOn(api, 'raw').mockRejectedValue(new Error('Lectura fallida'));

  await reconcileGovernedOperationsDelta(client, {
    cursor: 5,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'OperationalState' }],
  });

  expect(client.getQueryCache().find({ queryKey: ['persons', 'table'], exact: true })?.state.isInvalidated).toBe(true);
  expect(unrelated.state.isInvalidated).toBe(false);
});

it('difiere una consulta inactiva sin realizar lecturas HTTP', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const request = vi.spyOn(api, 'raw');
  const deferred = vi.fn();

  await reconcileGovernedOperationsDelta(client, {
    cursor: 6,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'OperationalState' }],
  }, { activeOnly: true, onDeferred: deferred });

  expect(request).not.toHaveBeenCalled();
  expect(deferred).toHaveBeenCalledWith(
    expect.any(String),
    expect.objectContaining({ entityId: personId }),
    6,
  );
});

it('reconcilia por id cuando la consulta correspondiente está activa', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const observer = new QueryObserver(client, {
    queryKey: ['persons', 'table'],
    queryFn: async () => [{ id: personId, name: 'Persona', governedOperations: [] }],
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person'),
  });
  const unsubscribe = observer.subscribe(() => undefined);
  const request = vi.spyOn(api, 'raw').mockResolvedValue([state(personId)]);

  await reconcileGovernedOperationsDelta(client, {
    cursor: 7,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'OperationalState' }],
  }, { activeOnly: true });

  expect(request).toHaveBeenCalledTimes(1);
  unsubscribe();
});

it('sin lector por id recupera el contenido autoritativo de la colección afectada', async () => {
  const client = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const loadPage = vi.fn(async () => [{ id: personId, name: 'Recargada', governedOperations: [] }]);
  const observer = new QueryObserver(client, {
    queryKey: ['persons', 'table'],
    queryFn: loadPage,
    staleTime: Number.POSITIVE_INFINITY,
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person'),
  });
  const unsubscribe = observer.subscribe(() => undefined);
  const request = vi.spyOn(api, 'raw').mockResolvedValue([state(personId)]);

  await reconcileGovernedOperationsDelta(client, {
    cursor: 8,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'RowChanged' }],
  }, { activeOnly: true });

  expect(request).not.toHaveBeenCalled();
  expect(loadPage).toHaveBeenCalledTimes(1);
  expect(client.getQueryData<GovernedRow[]>(['persons', 'table'])?.[0].name).toBe('Recargada');
  expect(client.getQueryCache().find({ queryKey: ['persons', 'table'], exact: true })?.state.isInvalidated)
    .toBe(false);
  unsubscribe();
});

it('aplica en otro QueryClient el estado resuelto sin repetir la lectura HTTP', () => {
  const first = clientWithRows([{ id: personId, name: 'Persona', governedOperations: [] }]);
  const second = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  second.getQueryCache().build(second, {
    queryKey: ['persons', 'table'],
    initialData: [{
      id: personId,
      name: 'Persona',
      governedOperations: [],
      deletionPending: true,
    }],
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person'),
  });
  const request = vi.spyOn(api, 'raw');

  applyGovernedOperationsResolution(second, {
    cursor: 9,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'OperationalState' }],
    states: [{ resourceType: 'Person', values: [state(personId)] }],
    records: [],
  });

  expect(request).not.toHaveBeenCalled();
  expect(second.getQueryData<Array<GovernedRow & { deletionPending?: boolean }>>(
    ['persons', 'table'],
  )?.[0].deletionPending).toBe(false);
  first.clear();
  second.clear();
});

it('el estado vacío prevalece sobre una fila atrasada y elimina la píldora en otra pestaña', () => {
  const secondary = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const staleRecord: GovernedRow = {
    id: personId,
    name: 'Persona actualizada',
    governedOperations: [runningOperation('Person', 'Update', 'Edición')],
  };
  secondary.getQueryCache().build(secondary, {
    queryKey: ['persons', 'table'],
    initialData: [{
      id: personId,
      name: 'Persona',
      governedOperations: [runningOperation('Person', 'Update', 'Edición')],
    }] satisfies GovernedRow[],
    meta: governedOperationArrayQueryMeta<GovernedRow>('Person'),
  });

  applyGovernedOperationsResolution(secondary, {
    cursor: 10,
    changes: [{ operationId, entityType: 'Person', entityId: personId, changeKind: 'RowChanged' }],
    records: [{
      resourceType: 'Person',
      values: [staleRecord],
    }],
    states: [{ resourceType: 'Person', values: [state(personId)] }],
  });

  const row = secondary.getQueryData<GovernedRow[]>(['persons', 'table'])?.[0];
  expect(row?.name).toBe('Persona actualizada');
  expect(row?.governedOperations).toEqual([]);
  secondary.clear();
});
