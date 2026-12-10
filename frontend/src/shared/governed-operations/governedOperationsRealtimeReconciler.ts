import type { Query, QueryClient } from '@tanstack/react-query';
import { focusManager } from '@tanstack/react-query';
import { z } from 'zod';
import { isOrganizationCatalogQueryKey } from '@/shared/utils/invalidateOrganizationCatalogs';
import { loadGovernedEntityStates } from './loadGovernedEntityStates';
import type { GovernedEntityRecord } from './governedEntityState';
import {
  governedOperationCacheAdapters,
  type GovernedOperationCacheAdapter,
} from './governedOperationQuery';
import {
  GOVERNED_REALTIME_ENTITY_TYPES,
  type GovernedResourceType,
} from './governedResourceState.types';

export const governedOperationRealtimeChangeKinds = [
  'OperationalState',
  'RowChanged',
  'ListComposition',
] as const;

export type GovernedOperationRealtimeChangeKind =
  typeof governedOperationRealtimeChangeKinds[number];

export const governedOperationRealtimeChangeSchema = z.object({
  operationId: z.string().uuid().nullish(),
  entityType: z.enum(GOVERNED_REALTIME_ENTITY_TYPES),
  entityId: z.string().uuid().nullish(),
  changeKind: z.enum(governedOperationRealtimeChangeKinds),
}).refine(change => Boolean(change.operationId || change.entityId)
  || change.changeKind === 'ListComposition', {
  message: 'El cambio debe identificar una operación, una entidad o la composición de una lista.',
});

export type GovernedOperationRealtimeChange = z.infer<
  typeof governedOperationRealtimeChangeSchema
>;

export const governedOperationsDeltaSchema = z.object({
  streamId: z.string().uuid().optional(),
  cursor: z.number().int().positive(),
  changes: z.array(governedOperationRealtimeChangeSchema).min(1),
});

export type GovernedOperationsDelta = z.infer<typeof governedOperationsDeltaSchema>;

interface RegisteredQuery {
  query: Query;
  adapter: GovernedOperationCacheAdapter;
}

interface StateMatch {
  entityIds: Set<string>;
  queryHashes: Set<string>;
}

interface RowMatch extends StateMatch {
  loadRecords: NonNullable<Extract<GovernedOperationCacheAdapter, { strategy: 'state' }>['loadRecords']>;
}

export interface GovernedOperationsResolution {
  streamId?: string;
  cursor: number;
  /** Cambios que quedaron resueltos por una lectura autoritativa acotada. */
  changes: readonly GovernedOperationRealtimeChange[];
  states: readonly {
    resourceType: GovernedResourceType;
    values: Awaited<ReturnType<typeof loadGovernedEntityStates>>;
  }[];
  records: readonly {
    resourceType: GovernedResourceType;
    values: readonly GovernedEntityRecord[];
  }[];
}

export interface GovernedOperationsReconciliationOptions {
  isCurrent?: () => boolean;
  activeOnly?: boolean;
  deferAll?: boolean;
  queryHashes?: ReadonlySet<string>;
  onDeferred?: (
    queryHash: string,
    change: GovernedOperationRealtimeChange,
    cursor: number,
    requiresRefresh?: boolean,
  ) => void;
}

function registeredQueries(
  queryClient: QueryClient,
  queryHashes?: ReadonlySet<string>,
): RegisteredQuery[] {
  return queryClient.getQueryCache().getAll().flatMap(query => {
    if (queryHashes && !queryHashes.has(query.queryHash)) return [];
    const adapters = governedOperationCacheAdapters(query);
    return query.state.data !== undefined
      ? adapters.map(adapter => ({ query, adapter }))
      : [];
  });
}

function matchingIds(
  registered: RegisteredQuery,
  change: GovernedOperationRealtimeChange,
): readonly string[] {
  if (!registered.adapter.changeEntityTypes.includes(change.entityType)) return [];
  const operationMatches = change.operationId
    ? registered.adapter.matchingEntityIds(
      registered.query.state.data,
      new Set([change.operationId]),
    )
    : [];
  const entityMatches = change.entityId
    ? registered.adapter.containedEntityIds(
      registered.query.state.data,
      new Set([change.entityId]),
    )
    : [];
  return [...new Set([...operationMatches, ...entityMatches])];
}

function isResourceRefresh(change: GovernedOperationRealtimeChange): boolean {
  return change.changeKind === 'ListComposition' && !change.entityId && !change.operationId;
}

function matchesDependency(registered: RegisteredQuery, change: GovernedOperationRealtimeChange): boolean {
  return registered.adapter.strategy === 'refresh' && registered.adapter.matchesAnyEntity === true
    && registered.adapter.changeEntityTypes.includes(change.entityType);
}

function cancelSupersededReads(queryClient: QueryClient, queryHashes: ReadonlySet<string>): Set<string> {
  const running = queryClient.getQueryCache().findAll({
    predicate: query => queryHashes.has(query.queryHash) && query.state.fetchStatus === 'fetching',
  });
  const snapshots = running.map(query => ({ queryKey: query.queryKey, data: query.state.data }));
  const interrupted = new Set(running.map(query => query.queryHash));
  if (interrupted.size === 0) return interrupted;
  // Cancelar impide que una respuesta iniciada antes del delta reponga el dato
  // anterior. Restaurar el snapshot actual conserva otros deltas ya aplicados.
  void queryClient.cancelQueries({ predicate: query => interrupted.has(query.queryHash) }, { silent: true });
  snapshots.forEach(snapshot => queryClient.setQueryData(snapshot.queryKey, snapshot.data));
  return interrupted;
}

const initialReadsAwaitingRefresh = new WeakSet<Promise<unknown>>();

function refreshAfterInitialReads(queryClient: QueryClient, delta: GovernedOperationsDelta,
  options: GovernedOperationsReconciliationOptions): void {
  for (const query of queryClient.getQueryCache().getAll()) {
    if (options.queryHashes && !options.queryHashes.has(query.queryHash)) continue;
    if (query.state.data !== undefined || query.state.fetchStatus !== 'fetching') continue;
    const adapters = governedOperationCacheAdapters(query);
    const change = delta.changes.find(change => isOrganizationCatalogQueryKey(query.queryKey)
      || adapters.some(adapter => adapter.changeEntityTypes.includes(change.entityType)
        && (isResourceRefresh(change) || adapter.collectionOwnerId === undefined || adapter.collectionOwnerId === change.entityId)));
    const pending = query.promise;
    if (!change || !pending || initialReadsAwaitingRefresh.has(pending)) continue;
    initialReadsAwaitingRefresh.add(pending);
    void pending.catch(() => undefined).then(() => {
      if (queryClient.getQueryCache().get(query.queryHash) !== query || (options.isCurrent && !options.isCurrent())) return;
      const visible = focusManager.isFocused() && query.isActive();
      void queryClient.invalidateQueries({ queryKey: query.queryKey, exact: true, refetchType: visible ? 'active' : 'none' });
      if (!visible) options.onDeferred?.(query.queryHash, change, delta.cursor, true);
    });
  }
}

function organizationScopeRefreshes(queryClient: QueryClient, delta: Pick<GovernedOperationsResolution, 'cursor' | 'changes'>,
  options: GovernedOperationsReconciliationOptions): Set<string> {
  const hashes = new Set<string>();
  if (delta.changes.length === 0) return hashes;
  for (const query of queryClient.getQueryCache().getAll()) {
    if (!isOrganizationCatalogQueryKey(query.queryKey)
      || (options.queryHashes && !options.queryHashes.has(query.queryHash))) continue;
    // La población y el acceso esperado del scope dependen de otras entidades,
    // incluso si sus filas actuales no contienen el ID que cambió.
    if (options.deferAll || (options.activeOnly && !query.isActive())) {
      options.onDeferred?.(query.queryHash, delta.changes[0], delta.cursor, true);
    } else {
      hashes.add(query.queryHash);
    }
  }
  return hashes;
}

export async function reconcileGovernedOperationsDelta(
  queryClient: QueryClient,
  delta: GovernedOperationsDelta,
  options: GovernedOperationsReconciliationOptions = {},
): Promise<GovernedOperationsResolution> {
  const changes = [...new Map(delta.changes.map(change => [
    `${change.operationId ?? ''}:${change.entityType}:${change.entityId ?? ''}:${change.changeKind}`,
    change,
  ])).values()];
  if (changes.length === 0) return { streamId: delta.streamId, cursor: delta.cursor, changes: [], states: [], records: [] };
  refreshAfterInitialReads(queryClient, delta, options);

  const queries = registeredQueries(queryClient, options.queryHashes)
    .filter(({ query }) => !isOrganizationCatalogQueryKey(query.queryKey));
  const stateMatches = new Map<GovernedResourceType, StateMatch>();
  const rowMatches = new Map<GovernedResourceType, RowMatch>();
  const refreshHashes = organizationScopeRefreshes(queryClient, delta, options);
  const rowFallbackHashes = new Set<string>();
  const listCompositionHashes = new Set<string>();

  for (const change of changes) {
    if (isResourceRefresh(change)) {
      for (const registered of queries) {
        if (!registered.adapter.changeEntityTypes.includes(change.entityType)) continue;
        if (options.deferAll || (options.activeOnly && !registered.query.isActive())) {
          options.onDeferred?.(registered.query.queryHash, change, delta.cursor);
        } else {
          refreshHashes.add(registered.query.queryHash);
        }
      }
      continue;
    }
    const collectionChanged = change.changeKind === 'ListComposition' || change.changeKind === 'RowChanged';
    if (collectionChanged) {
      for (const registered of queries) {
        if (registered.adapter.scope !== 'collection'
          || !registered.adapter.changeEntityTypes.includes(change.entityType)) continue;
        if (registered.adapter.collectionOwnerId !== undefined
          && registered.adapter.collectionOwnerId !== change.entityId) continue;
        if (registered.adapter.strategy === 'state'
          && registered.adapter.resourceType !== change.entityType) {
          const ids = matchingIds(registered, change);
          if (ids.length === 0) continue;
          if (options.deferAll || (options.activeOnly && !registered.query.isActive())) {
            options.onDeferred?.(registered.query.queryHash, change, delta.cursor);
            continue;
          }
          if (registered.adapter.loadRecords && registered.adapter.applyRecords) {
            const rowMatch = rowMatches.get(registered.adapter.resourceType) ?? {
              entityIds: new Set<string>(),
              queryHashes: new Set<string>(),
              loadRecords: registered.adapter.loadRecords,
            };
            ids.forEach(id => rowMatch.entityIds.add(id));
            rowMatch.queryHashes.add(registered.query.queryHash);
            rowMatches.set(registered.adapter.resourceType, rowMatch);
          } else {
            rowFallbackHashes.add(registered.query.queryHash);
          }
          const stateMatch = stateMatches.get(registered.adapter.resourceType) ?? {
            entityIds: new Set<string>(),
            queryHashes: new Set<string>(),
          };
          ids.forEach(id => stateMatch.entityIds.add(id));
          stateMatch.queryHashes.add(registered.query.queryHash);
          stateMatches.set(registered.adapter.resourceType, stateMatch);
          continue;
        }
        if (options.deferAll || (options.activeOnly && !registered.query.isActive())) {
          options.onDeferred?.(registered.query.queryHash, change, delta.cursor);
        } else {
          listCompositionHashes.add(registered.query.queryHash);
        }
      }
    }
    for (const registered of queries) {
      if (collectionChanged && registered.adapter.scope === 'collection') continue;
      const ids = matchingIds(registered, change);
      if (ids.length === 0 && !matchesDependency(registered, change)) continue;
      if (options.deferAll || (options.activeOnly && !registered.query.isActive())) {
        options.onDeferred?.(registered.query.queryHash, change, delta.cursor);
        continue;
      }
      if (registered.adapter.strategy === 'refresh') {
        refreshHashes.add(registered.query.queryHash);
        continue;
      }
      if (change.changeKind === 'RowChanged' || change.changeKind === 'ListComposition') {
        if (registered.adapter.loadRecords && registered.adapter.applyRecords) {
          const match = rowMatches.get(registered.adapter.resourceType) ?? {
            entityIds: new Set<string>(),
            queryHashes: new Set<string>(),
            loadRecords: registered.adapter.loadRecords,
          };
          ids.forEach(id => match.entityIds.add(id));
          match.queryHashes.add(registered.query.queryHash);
          rowMatches.set(registered.adapter.resourceType, match);
        } else {
          rowFallbackHashes.add(registered.query.queryHash);
        }
      }
      const match = stateMatches.get(registered.adapter.resourceType) ?? {
        entityIds: new Set<string>(),
        queryHashes: new Set<string>(),
      };
      ids.forEach(id => match.entityIds.add(id));
      match.queryHashes.add(registered.query.queryHash);
      stateMatches.set(registered.adapter.resourceType, match);
    }
  }

  const statesByType = new Map<GovernedResourceType, Awaited<ReturnType<typeof loadGovernedEntityStates>>>();
  const rowsByType = new Map<GovernedResourceType, readonly GovernedEntityRecord[]>();
  const failedHashes = new Set<string>();
  await Promise.all([...stateMatches].map(async ([resourceType, match]) => {
    try {
      statesByType.set(
        resourceType,
        await loadGovernedEntityStates(resourceType, [...match.entityIds]),
      );
    } catch {
      match.queryHashes.forEach(hash => failedHashes.add(hash));
    }
  }));
  await Promise.all([...rowMatches].map(async ([resourceType, match]) => {
    try {
      rowsByType.set(resourceType, await match.loadRecords([...match.entityIds]));
    } catch {
      match.queryHashes.forEach(hash => failedHashes.add(hash));
    }
  }));
  if (options.isCurrent && !options.isCurrent()) {
    return { streamId: delta.streamId, cursor: delta.cursor, changes: [], states: [], records: [] };
  }
  const interruptedHashes = cancelSupersededReads(queryClient, new Set([
    ...[...stateMatches.values()].flatMap(match => [...match.queryHashes]),
    ...[...rowMatches.values()].flatMap(match => [...match.queryHashes]),
  ]));

  // La fila efectiva puede terminar de persistirse antes o después que el
  // resumen operativo. Aplicar primero la fila y por último el estado
  // gobernado evita que una respuesta de detalle atrasada restaure una
  // píldora que el endpoint de estados ya declaró vacía.
  for (const { query, adapter } of queries) {
    if (adapter.strategy !== 'state' || !adapter.applyRecords) continue;
    const match = rowMatches.get(adapter.resourceType);
    const rows = rowsByType.get(adapter.resourceType);
    if (!match?.queryHashes.has(query.queryHash) || !rows) continue;
    queryClient.setQueryData(query.queryKey, current => current === undefined
      ? current
      : adapter.applyRecords!(current, rows));
  }

  for (const { query, adapter } of queries) {
    if (adapter.strategy !== 'state') continue;
    const match = stateMatches.get(adapter.resourceType);
    const states = statesByType.get(adapter.resourceType);
    if (!match?.queryHashes.has(query.queryHash) || !states) continue;
    queryClient.setQueryData(query.queryKey, current => current === undefined
      ? current
      : adapter.applyStates(current, states));
  }

  const invalidatedHashes = new Set([
    ...refreshHashes,
    ...failedHashes,
    ...interruptedHashes,
  ]);
  if (invalidatedHashes.size > 0) {
    await queryClient.invalidateQueries({
      predicate: query => invalidatedHashes.has(query.queryHash),
      refetchType: 'active',
    });
  }

  if (rowFallbackHashes.size > 0) {
    // El estado operativo no contiene los datos de la fila. Sin lector por ID,
    // recuperar la consulta afectada para no dejar su contenido anterior.
    await queryClient.invalidateQueries({
      predicate: query => rowFallbackHashes.has(query.queryHash),
      refetchType: 'active',
    });
  }

  if (listCompositionHashes.size > 0) {
    await queryClient.invalidateQueries({
      predicate: query => listCompositionHashes.has(query.queryHash),
      refetchType: 'active',
    });
  }

  const resolvedChanges = changes.filter(change => change.changeKind !== 'ListComposition'
    && queries.some(registered => registered.adapter.strategy === 'state'
      && statesByType.has(registered.adapter.resourceType)
      && matchingIds(registered, change).length > 0));

  return {
    streamId: delta.streamId,
    cursor: delta.cursor,
    changes: resolvedChanges,
    states: [...statesByType].map(([resourceType, values]) => ({ resourceType, values })),
    records: [...rowsByType].map(([resourceType, values]) => ({ resourceType, values })),
  };
}

/** Aplica una resolución obtenida por otra pestaña sin realizar nuevas lecturas HTTP. */
export function applyGovernedOperationsResolution(
  queryClient: QueryClient,
  resolution: GovernedOperationsResolution,
  options: GovernedOperationsReconciliationOptions = {},
): void {
  if (resolution.states.length === 0 && resolution.records.length === 0) return;
  const states = new Map(resolution.states.map(item => [item.resourceType, item.values]));
  const records = new Map(resolution.records.map(item => [item.resourceType, item.values]));
  const refreshHashes = organizationScopeRefreshes(queryClient, resolution, options);
  const queries = registeredQueries(queryClient).filter(({ query }) => !isOrganizationCatalogQueryKey(query.queryKey));
  const interruptedHashes = cancelSupersededReads(queryClient, new Set(queries
    .filter(registered => registered.adapter.strategy === 'state'
      && resolution.changes.some(change => matchingIds(registered, change).length > 0))
    .map(registered => registered.query.queryHash)));
  for (const { query, adapter } of queries) {
    const registered = { query, adapter };
    for (const change of resolution.changes) {
      if (adapter.collectionOwnerId !== undefined && adapter.collectionOwnerId !== change.entityId) continue;
      const collectionChanged = change.changeKind !== 'OperationalState' && adapter.scope === 'collection'
        && adapter.changeEntityTypes.includes(change.entityType)
        && (adapter.strategy === 'refresh' || adapter.resourceType === change.entityType);
      if (!collectionChanged && matchingIds(registered, change).length === 0 && !matchesDependency(registered, change)) continue;
      const needsRead = interruptedHashes.has(query.queryHash) || collectionChanged || adapter.strategy === 'refresh'
        || (change.changeKind !== 'OperationalState' && !records.has(adapter.resourceType));
      if (!needsRead) continue;
      if (options.deferAll || (options.activeOnly && !query.isActive())) {
        if (interruptedHashes.has(query.queryHash)) options.onDeferred?.(query.queryHash, change, resolution.cursor, true);
        else options.onDeferred?.(query.queryHash, change, resolution.cursor);
      } else {
        refreshHashes.add(query.queryHash);
      }
    }
    if (adapter.strategy !== 'state') continue;
    const incomingStates = states.get(adapter.resourceType);
    const incomingRecords = records.get(adapter.resourceType);
    if (!incomingStates && (!incomingRecords || !adapter.applyRecords)) continue;
    queryClient.setQueryData(query.queryKey, current => {
      if (current === undefined) return current;
      const withRecords = incomingRecords && adapter.applyRecords
        ? adapter.applyRecords(current, incomingRecords)
        : current;
      return incomingStates ? adapter.applyStates(withRecords, incomingStates) : withRecords;
    });
  }
  if (refreshHashes.size > 0) {
    void queryClient.invalidateQueries({
      predicate: query => refreshHashes.has(query.queryHash),
      refetchType: 'active',
    });
  }
}
