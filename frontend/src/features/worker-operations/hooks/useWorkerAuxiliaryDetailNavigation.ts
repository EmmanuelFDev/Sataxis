import { useCallback, useEffect, useMemo } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import {
  readEntityDetailHistoryScope,
  stripEntitySelectionState,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

export type WorkerOperationsTab = 'jobs' | 'workers' | 'commands' | 'statistics';
type AuxiliaryTab = Extract<WorkerOperationsTab, 'workers' | 'commands'>;
type AuxiliaryIdKey = 'workerNodeId' | 'workerCommandId';
type AuxiliarySnapshotKey = 'workerNodeSnapshot' | 'workerCommandSnapshot';

const WORKER_DETAIL_STATE_KEYS = [
  'itemId',
  'workerNodeId',
  'workerCommandId',
  'workerNodeSnapshot',
  'workerCommandSnapshot',
] as const;

function stateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function stateId(state: unknown, key: AuxiliaryIdKey): string | null {
  const value = stateRecord(state)[key];
  return typeof value === 'string' && value.trim() ? value : null;
}

export function useWorkerAuxiliaryDetailNavigation<T extends { id: EntityId }>({
  items,
  idKey,
  snapshotKey,
  parseSnapshot,
  tab,
  scope,
}: {
  items: readonly T[];
  idKey: AuxiliaryIdKey;
  snapshotKey?: AuxiliarySnapshotKey;
  parseSnapshot?: (value: unknown) => T | null;
  tab: AuxiliaryTab;
  scope: string;
}) {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const selectedId = stateId(location.state, idKey);
  const storedSnapshot = snapshotKey
    ? stateRecord(location.state)[snapshotKey]
    : undefined;
  const selectedItem = useMemo(() => {
    if (!selectedId) return null;
    const current = items.find(item => String(item.id) === selectedId);
    if (current) return current;
    const parsedSnapshot = parseSnapshot?.(storedSnapshot) ?? null;
    return parsedSnapshot && String(parsedSnapshot.id) === selectedId
      ? parsedSnapshot
      : null;
  }, [items, parseSnapshot, selectedId, storedSnapshot]);

  const writeSelection = useCallback((
    item: T | null,
    closeBehavior: 'back' | 'replace' = 'back',
    forceReplace = false,
  ) => {
    const cleanState = stripEntitySelectionState(
      location.state,
      WORKER_DETAIL_STATE_KEYS,
    ) ?? {};
    const stateBase = item && snapshotKey
      ? { ...cleanState, [snapshotKey]: item }
      : cleanState;
    navigateEntity(
      {
        strategy: 'state',
        preserveCurrentSearch: true,
        selection: [
          ['workerOperationsTab', tab],
          ['itemId', null],
          ['workerNodeId', idKey === 'workerNodeId' ? item?.id ?? null : null],
          ['workerCommandId', idKey === 'workerCommandId' ? item?.id ?? null : null],
        ],
        detailHistory: {
          scope,
          open: item !== null,
          currentOpen: selectedId !== null,
          closeBehavior,
        },
      },
      {
        replace: forceReplace || undefined,
        state: Object.keys(stateBase).length > 0 ? stateBase : null,
      },
    );
  }, [idKey, location.state, navigateEntity, scope, selectedId, snapshotKey, tab]);

  useEffect(() => {
    if (!selectedId || !selectedItem) return;
    writeSelection(selectedItem, 'replace', true);
  }, [selectedId, selectedItem, writeSelection]);

  return {
    selectedId,
    selectedItem,
    selectItem: (item: T) => writeSelection(item),
    clearSelection: () => writeSelection(null),
    replaceSelection: (item: T | null) => writeSelection(item, 'replace'),
  };
}

export function useWorkerOperationsTabNavigation(): {
  activeTab: WorkerOperationsTab;
  selectTab: (tab: WorkerOperationsTab) => void;
} {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const explicitTab = stateRecord(location.state).workerOperationsTab;
  const activeTab: WorkerOperationsTab =
    explicitTab === 'workers' || explicitTab === 'commands' || explicitTab === 'statistics'
      ? explicitTab
      : 'jobs';

  const selectTab = useCallback((tab: WorkerOperationsTab) => {
    const cleanState = stripEntitySelectionState(
      location.state,
      WORKER_DETAIL_STATE_KEYS,
    ) ?? null;
    const currentState = stateRecord(location.state);
    const currentOpen = WORKER_DETAIL_STATE_KEYS
      .filter(key => key.endsWith('Id'))
      .some(key => Boolean(currentState[key]));
    navigateEntity(
      {
        strategy: 'state',
        preserveCurrentSearch: true,
        selection: [
          ['workerOperationsTab', tab],
          ['itemId', null],
          ['workerNodeId', null],
          ['workerCommandId', null],
        ],
        detailHistory: {
          scope: readEntityDetailHistoryScope(location.state) ?? 'worker:tab',
          open: false,
          currentOpen,
          closeBehavior: 'replace',
        },
      },
      { replace: true, state: cleanState },
    );
  }, [location.state, navigateEntity]);

  return { activeTab, selectTab };
}
