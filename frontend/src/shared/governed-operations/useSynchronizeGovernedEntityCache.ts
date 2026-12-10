import { useEffect } from 'react';
import {
  useQueryClient,
  type QueryClient,
  type QueryKey,
} from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import {
  applyGovernedEntityStates,
  type GovernedEntityRecord,
  type GovernedEntityState,
} from './governedEntityState';

export interface GovernedEntityDetailSnapshot extends GovernedEntityRecord {
  id: EntityId;
  isDeleted?: boolean;
}

type GovernedCollectionKey = 'items' | 'nodes' | 'units';

interface GovernedEntityCollection {
  items?: GovernedEntityDetailSnapshot[];
  nodes?: GovernedEntityDetailSnapshot[];
  units?: GovernedEntityDetailSnapshot[];
  total?: number;
  [key: string]: unknown;
}

function queryKeyStartsWith(queryKey: QueryKey, prefix: QueryKey): boolean {
  return prefix.length <= queryKey.length
    && prefix.every((part, index) => Object.is(part, queryKey[index]));
}

function hasSameGovernedState(
  current: GovernedEntityDetailSnapshot,
  next: GovernedEntityDetailSnapshot,
): boolean {
  return current.governedOperations === next.governedOperations
    && current.pendingOperations === next.pendingOperations
    && current.isDeleted === next.isDeleted
    && current.deletionPending === next.deletionPending
    && current.deletionTaskId === next.deletionTaskId
    && current.stateChangePending === next.stateChangePending
    && current.stateChangeTaskId === next.stateChangeTaskId
    && current.pendingStateOperation === next.pendingStateOperation
    && current.modelChangePending === next.modelChangePending
    && current.modelChangeTaskId === next.modelChangeTaskId
    && current.pendingChanges === next.pendingChanges
    && current.creationPending === next.creationPending;
}

function synchronizeCollection(
  current: GovernedEntityCollection,
  detail: GovernedEntityDetailSnapshot,
  state: GovernedEntityState,
  collectionKey: GovernedCollectionKey,
): GovernedEntityCollection {
  const records = current[collectionKey];
  if (!Array.isArray(records)) return current;

  let found = false;
  let removed = false;
  let changed = false;
  const nextRecords = records.flatMap(record => {
    if (String(record.id) !== String(detail.id)) return [record];
    found = true;
    const [next] = applyGovernedEntityStates([record], [state]);
    if (!next) {
      removed = true;
      changed = true;
      return [];
    }
    if (hasSameGovernedState(record, next)) return [record];
    changed = true;
    return [next];
  });

  if (!found || !changed) return current;
  return {
    ...current,
    [collectionKey]: nextRecords,
    ...(removed && typeof current.total === 'number'
      ? { total: Math.max(0, current.total - 1) }
      : {}),
  };
}

export function synchronizeGovernedEntityCollection(
  queryClient: QueryClient,
  queryKey: QueryKey,
  detail: GovernedEntityDetailSnapshot,
  collectionKey: GovernedCollectionKey = 'items',
  detailUpdatedAt = Number.POSITIVE_INFINITY,
): void {
  const state: GovernedEntityState = {
    entityId: detail.id,
    isDeleted: detail.isDeleted === true,
    governedOperations: detail.governedOperations ?? [],
    pendingOperations: detail.pendingOperations,
    creationPending: detail.creationPending,
  };

  const queries = queryClient.getQueryCache().findAll({ queryKey, exact: false });
  for (const query of queries) {
    // Una ficha anterior no puede volver a instalar su estado sobre una tabla más reciente.
    if (query.state.dataUpdatedAt > detailUpdatedAt) continue;
    const current = query.state.data as GovernedEntityCollection | undefined;
    if (!current) continue;
    const next = synchronizeCollection(current, detail, state, collectionKey);
    if (next === current) continue;
    queryClient.setQueryData(query.queryKey, next);
  }
}

export function useSynchronizeGovernedEntityCache({
  detail,
  tableQueryKey,
  collectionKey = 'items',
  enabled = true,
  detailUpdatedAt,
}: {
  detail: GovernedEntityDetailSnapshot | null | undefined;
  tableQueryKey: QueryKey;
  collectionKey?: GovernedCollectionKey;
  enabled?: boolean;
  detailUpdatedAt: number;
}): void {
  const queryClient = useQueryClient();

  useEffect(() => {
    if (!enabled || !detail) return undefined;

    let synchronizing = false;
    const synchronize = () => {
      if (synchronizing) return;
      synchronizing = true;
      try {
        synchronizeGovernedEntityCollection(
          queryClient,
          tableQueryKey,
          detail,
          collectionKey,
          detailUpdatedAt,
        );
      } finally {
        synchronizing = false;
      }
    };

    synchronize();
    return queryClient.getQueryCache().subscribe(event => {
      if (event.type !== 'updated'
        || !queryKeyStartsWith(event.query.queryKey, tableQueryKey)) return;
      synchronize();
    });
  }, [collectionKey, detail, detailUpdatedAt, enabled, queryClient, tableQueryKey]);
}
