import type { Query, QueryMeta } from '@tanstack/react-query';
import {
  applyGovernedEntityStates,
  mergePreservingGovernedEntityMetadata,
  visibleEntityOperations,
  type GovernedEntityRecord,
  type GovernedEntityState,
} from './governedEntityState';
import type {
  GovernedRealtimeEntityType,
  GovernedResourceType,
} from './governedResourceState.types';
import { isDeepEqual } from '@/shared/utils/isDeepEqual';

export const GOVERNED_OPERATION_SIGNALR_THROTTLE_MS = 2_000;

interface GovernedOperationCacheAdapterBase {
  changeEntityTypes: readonly GovernedRealtimeEntityType[];
  scope: 'item' | 'collection';
  collectionOwnerId?: string;
  containedEntityIds(data: unknown, entityIds: ReadonlySet<string>): readonly string[];
  matchingEntityIds(data: unknown, operationIds: ReadonlySet<string>): readonly string[];
}

export interface GovernedOperationStateCacheAdapter extends GovernedOperationCacheAdapterBase {
  strategy: 'state';
  resourceType: GovernedResourceType;
  applyStates(data: unknown, states: readonly GovernedEntityState[]): unknown;
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly GovernedEntityRecord[]>;
  applyRecords?: (data: unknown, records: readonly GovernedEntityRecord[]) => unknown;
}

export interface GovernedOperationRefreshCacheAdapter extends GovernedOperationCacheAdapterBase {
  strategy: 'refresh';
  matchesAnyEntity?: boolean;
}

export type GovernedOperationCacheAdapter =
  | GovernedOperationStateCacheAdapter
  | GovernedOperationRefreshCacheAdapter;

/** Proyecciones cuyo resultado depende de entidades que no son sus filas. */
export function governedOperationDependencyRefreshQueryMeta(
  ...changeEntityTypes: readonly GovernedRealtimeEntityType[]
): GovernedOperationQueryMeta {
  return { governedOperationSurface: true, governedOperationCacheAdapters: [{
    strategy: 'refresh', scope: 'collection', changeEntityTypes, matchesAnyEntity: true,
    containedEntityIds: () => [], matchingEntityIds: () => [],
  }] };
}

export type GovernedOperationQueryMeta = QueryMeta & {
  governedOperationSurface: true;
  governedOperationCacheAdapters: readonly GovernedOperationCacheAdapter[];
};

function createCollectionAdapter<TData, TRecord extends GovernedEntityRecord>(
  entityType: GovernedResourceType,
  scope: 'item' | 'collection',
  records: (data: TData) => readonly TRecord[],
  replaceRecords: (data: TData, nextRecords: readonly TRecord[]) => TData,
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly TRecord[]>,
  changeEntityTypes: readonly GovernedRealtimeEntityType[] = [entityType],
): GovernedOperationCacheAdapter {
  return {
    strategy: 'state',
    resourceType: entityType,
    changeEntityTypes,
    scope,
    containedEntityIds(data, entityIds) {
      return records(data as TData)
        .map(record => String(record.id ?? ''))
        .filter(id => id.length > 0 && entityIds.has(id));
    },
    matchingEntityIds(data, operationIds) {
      return records(data as TData)
        .filter(record => visibleEntityOperations(record).some(operation => operationIds.has(operation.taskId)))
        .map(record => String(record.id ?? ''))
        .filter(Boolean);
    },
    applyStates(data, states) {
      const current = records(data as TData);
      const next = applyGovernedEntityStates(current, states);
      return next === current ? data : replaceRecords(data as TData, next);
    },
    loadRecords,
    applyRecords(data, incomingRecords) {
      const replacements = new Map(incomingRecords.map(record => [String(record.id ?? ''), record as TRecord]));
      const current = records(data as TData);
      let changed = false;
      const next = current.map(record => {
        const replacement = replacements.get(String(record.id ?? ''));
        if (!replacement) return record;
        changed = true;
        return mergePreservingGovernedEntityMetadata(record, replacement);
      });
      return changed ? replaceRecords(data as TData, next) : data;
    },
  };
}

export function governedOperationRefreshQueryMeta<TData, TRecord extends GovernedEntityRecord>(
  changeEntityTypes: readonly GovernedRealtimeEntityType[],
  records: (data: TData) => readonly TRecord[],
  scope: 'item' | 'collection' = 'collection',
): GovernedOperationQueryMeta {
  const adapter: GovernedOperationRefreshCacheAdapter = {
    strategy: 'refresh',
    changeEntityTypes,
    scope,
    containedEntityIds(data, entityIds) {
      return records(data as TData)
        .map(record => String(record.id ?? ''))
        .filter(id => id.length > 0 && entityIds.has(id));
    },
    matchingEntityIds(data, operationIds) {
      return records(data as TData)
        .filter(record => visibleEntityOperations(record).some(operation => operationIds.has(operation.taskId)))
        .map(record => String(record.id ?? ''))
        .filter(Boolean);
    },
  };
  return { governedOperationSurface: true, governedOperationCacheAdapters: [adapter] };
}

export function governedOperationIdsRefreshQueryMeta<TData>(
  changeEntityTypes: readonly GovernedRealtimeEntityType[],
  operationIds: (data: TData) => readonly string[],
  scope: 'item' | 'collection' = 'item',
): GovernedOperationQueryMeta {
  const adapter: GovernedOperationRefreshCacheAdapter = {
    strategy: 'refresh',
    changeEntityTypes,
    scope,
    containedEntityIds: () => [],
    matchingEntityIds(data, changedOperationIds) {
      return operationIds(data as TData).filter(operationId => changedOperationIds.has(operationId));
    },
  };
  return { governedOperationSurface: true, governedOperationCacheAdapters: [adapter] };
}

export function combineGovernedOperationQueryMeta(
  ...metas: readonly GovernedOperationQueryMeta[]
): GovernedOperationQueryMeta {
  return {
    governedOperationSurface: true,
    governedOperationCacheAdapters: metas.flatMap(meta => meta.governedOperationCacheAdapters),
  };
}

/** Una relación puede estar vacía mientras su alta se gobierna sobre el padre. */
export function governedRelatedCollectionQueryMeta(
  parentType: GovernedRealtimeEntityType,
  parentId: string | null | undefined,
): GovernedOperationQueryMeta {
  return {
    governedOperationSurface: true,
    governedOperationCacheAdapters: parentId ? [{
      strategy: 'refresh',
      changeEntityTypes: [parentType],
      scope: 'collection',
      collectionOwnerId: parentId,
      containedEntityIds: () => [],
      matchingEntityIds: () => [],
    }] : [],
  };
}

export function governedOperationCollectionQueryMeta<TData, TRecord extends GovernedEntityRecord>(
  entityType: GovernedResourceType,
  records: (data: TData) => readonly TRecord[],
  replaceRecords: (data: TData, nextRecords: readonly TRecord[]) => TData,
  scope: 'item' | 'collection' = 'collection',
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly TRecord[]>,
  changeEntityTypes: readonly GovernedRealtimeEntityType[] = [entityType],
): GovernedOperationQueryMeta {
  return {
    governedOperationSurface: true,
    governedOperationCacheAdapters: [createCollectionAdapter(
      entityType,
      scope,
      records,
      replaceRecords,
      loadRecords,
      changeEntityTypes,
    )],
  };
}

export function governedOperationPartitionedCollectionQueryMeta<
  TData,
  TRecord extends GovernedEntityRecord,
>(
  entityTypes: readonly GovernedResourceType[],
  records: (data: TData) => readonly TRecord[],
  entityTypeOf: (record: TRecord) => GovernedResourceType,
  replaceRecords: (data: TData, nextRecords: readonly TRecord[]) => TData,
): GovernedOperationQueryMeta {
  return {
    governedOperationSurface: true,
    governedOperationCacheAdapters: entityTypes.map(entityType => createCollectionAdapter<TData, TRecord>(
      entityType,
      'collection',
      data => records(data).filter(record => entityTypeOf(record) === entityType),
      (data, nextPartition) => {
        const replacements = new Map(nextPartition.map(record => [String(record.id ?? ''), record]));
        const nextRecords = records(data).map(record => entityTypeOf(record) === entityType
          ? replacements.get(String(record.id ?? '')) ?? record
          : record);
        return replaceRecords(data, nextRecords);
      },
    )),
  };
}

export function governedOperationPagedQueryMeta<
  TRecord extends GovernedEntityRecord,
  TData extends { items: readonly TRecord[] } = { items: readonly TRecord[] },
>(
  entityType: GovernedResourceType,
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly TRecord[]>,
  changeEntityTypes: readonly GovernedRealtimeEntityType[] = [entityType],
): GovernedOperationQueryMeta {
  return governedOperationCollectionQueryMeta<TData, TRecord>(
    entityType,
    data => data.items,
    (data, items) => ({ ...data, items }) as TData,
    'collection',
    loadRecords,
    changeEntityTypes,
  );
}

export interface GovernedOperationInfiniteData<TPage> {
  pages: readonly TPage[];
  pageParams: readonly unknown[];
}

export function governedOperationInfinitePagedQueryMeta<
  TRecord extends GovernedEntityRecord,
  TPage extends { items: readonly TRecord[] },
  TData extends GovernedOperationInfiniteData<TPage> = GovernedOperationInfiniteData<TPage>,
>(entityType: GovernedResourceType): GovernedOperationQueryMeta {
  return governedOperationCollectionQueryMeta<TData, TRecord>(
    entityType,
    data => data.pages.flatMap(page => page.items),
    (data, items) => {
      let offset = 0;
      let changed = false;
      const pages = data.pages.map(page => {
        const nextItems = items.slice(offset, offset + page.items.length);
        offset += page.items.length;
        const pageChanged = nextItems.some((item, index) => item !== page.items[index]);
        if (!pageChanged) return page;
        changed = true;
        return { ...page, items: nextItems };
      });
      return changed ? { ...data, pages } : data;
    },
  );
}

export function governedOperationArrayQueryMeta<TRecord extends GovernedEntityRecord>(
  entityType: GovernedResourceType,
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly TRecord[]>,
  changeEntityTypes: readonly GovernedRealtimeEntityType[] = [entityType],
): GovernedOperationQueryMeta {
  return governedOperationCollectionQueryMeta<readonly TRecord[], TRecord>(
    entityType,
    data => data,
    (_data, items) => items,
    'collection',
    loadRecords,
    changeEntityTypes,
  );
}

export function governedOperationItemQueryMeta<TRecord extends GovernedEntityRecord>(
  entityType: GovernedResourceType,
  loadRecords?: (entityIds: readonly string[]) => Promise<readonly TRecord[]>,
  changeEntityTypes: readonly GovernedRealtimeEntityType[] = [entityType],
): GovernedOperationQueryMeta {
  return governedOperationCollectionQueryMeta<TRecord, TRecord>(
    entityType,
    data => [data],
    (data, items) => items[0] ?? data,
    'item',
    loadRecords,
    changeEntityTypes,
  );
}

export function governedOperationPagedRefreshQueryMeta<
  TRecord extends GovernedEntityRecord,
  TData extends { items: readonly TRecord[] },
>(...changeEntityTypes: readonly GovernedRealtimeEntityType[]): GovernedOperationQueryMeta {
  return governedOperationRefreshQueryMeta<TData, TRecord>(
    changeEntityTypes,
    data => data.items,
  );
}

export function governedOperationArrayRefreshQueryMeta<TRecord extends GovernedEntityRecord>(
  ...changeEntityTypes: readonly GovernedRealtimeEntityType[]
): GovernedOperationQueryMeta {
  return governedOperationRefreshQueryMeta<readonly TRecord[], TRecord>(
    changeEntityTypes,
    data => data,
  );
}

export function governedOperationItemRefreshQueryMeta<TRecord extends GovernedEntityRecord>(
  ...changeEntityTypes: readonly GovernedRealtimeEntityType[]
): GovernedOperationQueryMeta {
  return governedOperationRefreshQueryMeta<TRecord, TRecord>(
    changeEntityTypes,
    data => [data],
    'item',
  );
}

export function governedOperationInfinitePagedRefreshQueryMeta<
  TRecord extends GovernedEntityRecord,
  TPage extends { items: readonly TRecord[] },
  TData extends GovernedOperationInfiniteData<TPage> = GovernedOperationInfiniteData<TPage>,
>(...changeEntityTypes: readonly GovernedRealtimeEntityType[]): GovernedOperationQueryMeta {
  return governedOperationRefreshQueryMeta<TData, TRecord>(
    changeEntityTypes,
    data => data.pages.flatMap(page => page.items),
  );
}

export function governedEntityStateCollectionQueryMeta<TData>(
  entityType: GovernedResourceType,
  statesOf: (data: TData) => readonly GovernedEntityState[],
  replaceStates: (data: TData, states: readonly GovernedEntityState[]) => TData,
  scope: 'item' | 'collection' = 'collection',
): GovernedOperationQueryMeta {
  const adapter: GovernedOperationCacheAdapter = {
    strategy: 'state',
    resourceType: entityType,
    changeEntityTypes: [entityType],
    scope,
    containedEntityIds(data, entityIds) {
      return statesOf(data as TData)
        .map(state => state.entityId)
        .filter(id => entityIds.has(id));
    },
    matchingEntityIds(data, operationIds) {
      return statesOf(data as TData)
        .filter(state => visibleEntityOperations(state).some(operation => operationIds.has(operation.taskId)))
        .map(state => state.entityId);
    },
    applyStates(data, states) {
      const current = data as TData;
      const incoming = new Map(states.map(state => [state.entityId, state]));
      let changed = false;
      const currentStates = statesOf(current);
      const nextStates = currentStates.map(state => {
        const next = incoming.get(state.entityId);
        if (!next || isDeepEqual(state, next)) return state;
        changed = true;
        return next;
      });
      return changed ? replaceStates(current, nextStates) : data;
    },
  };
  return { governedOperationSurface: true, governedOperationCacheAdapters: [adapter] };
}

export function governedEntityStatesQueryMeta<TData extends { states: readonly GovernedEntityState[] }>(
  entityType: GovernedResourceType,
): GovernedOperationQueryMeta {
  return governedEntityStateCollectionQueryMeta<TData>(
    entityType,
    data => data.states,
    (data, states) => ({ ...data, states }),
  );
}

export function governedEntityStateArrayQueryMeta(
  entityType: GovernedResourceType,
): GovernedOperationQueryMeta {
  const wrapped = governedEntityStatesQueryMeta<{ states: readonly GovernedEntityState[] }>(entityType);
  return {
    governedOperationSurface: true,
    governedOperationCacheAdapters: wrapped.governedOperationCacheAdapters.map(adapter => {
      if (adapter.strategy !== 'state') {
        throw new Error('El adaptador de estados gobernados debe usar reconciliación por estado.');
      }
      return {
        ...adapter,
        containedEntityIds: (data: unknown, entityIds: ReadonlySet<string>) => adapter.containedEntityIds({ states: data as GovernedEntityState[] }, entityIds),
        matchingEntityIds: (data: unknown, operationIds: ReadonlySet<string>) => adapter.matchingEntityIds({ states: data as GovernedEntityState[] }, operationIds),
        applyStates: (data: unknown, states: readonly GovernedEntityState[]) => {
          const result = adapter.applyStates({ states: data as GovernedEntityState[] }, states) as { states: readonly GovernedEntityState[] };
          return result.states === data ? data : result.states;
        },
      };
    }),
  };
}

export function governedEntityStateQueryMeta(
  entityType: GovernedResourceType,
): GovernedOperationQueryMeta {
  const adapter: GovernedOperationCacheAdapter = {
    strategy: 'state',
    resourceType: entityType,
    changeEntityTypes: [entityType],
    scope: 'item',
    containedEntityIds(data, entityIds) {
      const state = data as GovernedEntityState;
      return entityIds.has(state.entityId) ? [state.entityId] : [];
    },
    matchingEntityIds(data, operationIds) {
      const state = data as GovernedEntityState;
      return visibleEntityOperations(state).some(operation => operationIds.has(operation.taskId))
        ? [state.entityId]
        : [];
    },
    applyStates(data, states) {
      const current = data as GovernedEntityState;
      const next = states.find(state => state.entityId === current.entityId);
      return next && !isDeepEqual(current, next) ? next : data;
    },
  };
  return { governedOperationSurface: true, governedOperationCacheAdapters: [adapter] };
}

export function governedOperationSignalRDelay(
  lastRefreshAt: number | null,
  now: number,
): number {
  if (lastRefreshAt === null) return 0;
  return Math.max(
    0,
    GOVERNED_OPERATION_SIGNALR_THROTTLE_MS - (now - lastRefreshAt),
  );
}

export function isGovernedOperationQuery(query: Query): boolean {
  return query.meta?.governedOperationSurface === true;
}

export function governedOperationCacheAdapters(query: Query): GovernedOperationCacheAdapter[] {
  const adapters = query.meta?.governedOperationCacheAdapters;
  if (!Array.isArray(adapters)) return [];
  return adapters.filter((adapter): adapter is GovernedOperationCacheAdapter => adapter && typeof adapter === 'object'
    && 'containedEntityIds' in adapter && typeof adapter.containedEntityIds === 'function'
    && 'matchingEntityIds' in adapter && typeof adapter.matchingEntityIds === 'function'
    && 'strategy' in adapter && (adapter.strategy === 'state' || adapter.strategy === 'refresh')
    && 'changeEntityTypes' in adapter && Array.isArray(adapter.changeEntityTypes)
    && 'scope' in adapter && (adapter.scope === 'item' || adapter.scope === 'collection'));
}
