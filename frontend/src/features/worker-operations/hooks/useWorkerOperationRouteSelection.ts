import { useCallback, useEffect, useMemo, useRef } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import {
  ENTITY_DETAIL_HISTORY_STATE_KEY,
  resolveEntityNavigation,
  stripEntitySelectionState,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

const LEGACY_QUERY_KEYS = ['viewId', 'editId', 'focusId', 'id'] as const;
const LEGACY_STATE_KEYS = [
  'viewId',
  'editId',
  'focusId',
  'itemId',
  'personId',
  'runId',
  'id',
  'mode',
] as const;

function readLegacyStateId(state: unknown): EntityId | null {
  if (!state || typeof state !== 'object') return null;
  const candidate = state as Record<string, unknown>;
  for (const key of ['viewId', 'itemId', 'focusId', 'id'] as const) {
    const value = candidate[key];
    if (typeof value === 'string' && value.trim()) return value;
    if (typeof value === 'number') return String(value);
  }
  return null;
}

function readCanonicalStateId(state: unknown): EntityId | null {
  if (!state || typeof state !== 'object' || Array.isArray(state)) return null;
  const value = (state as Record<string, unknown>).itemId;
  if (typeof value === 'string' && value.trim()) return value;
  if (typeof value === 'number') return String(value);
  return null;
}

export function useWorkerOperationRouteSelection(
  onSelectionChange?: (id: EntityId | null) => void,
) {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const closingSelectionRef = useRef(false);
  const pendingOpenRef = useRef<EntityId | null>(null);

  const stateId = readCanonicalStateId(location.state);
  const legacyStateId = stateId ? null : readLegacyStateId(location.state);
  const navigation = useMemo(
    () =>
      resolveEntityNavigation<'view'>({
        state: stateId ? { id: stateId, mode: 'view' } : null,
        legacyState: legacyStateId
          ? { id: legacyStateId, mode: 'view' }
          : null,
      }),
    [legacyStateId, stateId],
  );
  const cleanState = useMemo(
    () => stripEntitySelectionState(location.state, LEGACY_STATE_KEYS),
    [location.state],
  );
  const writeSelection = useCallback(
    (
      id: EntityId | null,
      closeBehavior: 'back' | 'replace' = 'back',
      forceReplace = false,
    ) => {
      navigateEntity(
        {
          strategy: 'state',
          preserveCurrentSearch: true,
          selection: [
            ['itemId', id],
            ...LEGACY_QUERY_KEYS.map((key) => [key, null] as const),
          ],
          detailHistory: {
            scope: 'worker:queue-item',
            open: id !== null,
            currentOpen: navigation.id !== null,
            closeBehavior,
          },
        },
        { replace: forceReplace || undefined, state: cleanState ?? null },
      );
    },
    [cleanState, navigateEntity, navigation.id],
  );

  const pushSelection = useCallback((id: EntityId) => {
    navigateEntity(
      {
        strategy: 'state',
        preserveCurrentSearch: true,
        selection: [
          ['itemId', id],
          ...LEGACY_QUERY_KEYS.map((key) => [key, null] as const),
          [ENTITY_DETAIL_HISTORY_STATE_KEY, 'worker:queue-item'],
        ],
      },
      { state: cleanState ?? null },
    );
  }, [cleanState, navigateEntity]);

  const openItem = useCallback((id: EntityId) => {
    if (closingSelectionRef.current) {
      pendingOpenRef.current = id;
    } else {
      pushSelection(id);
    }
    onSelectionChange?.(id);
  }, [onSelectionChange, pushSelection]);

  useEffect(() => {
    if (!closingSelectionRef.current || navigation.id !== null) return;
    closingSelectionRef.current = false;
    const pendingId = pendingOpenRef.current;
    pendingOpenRef.current = null;
    if (pendingId !== null) pushSelection(pendingId);
  }, [navigation.id, pushSelection]);

  useEffect(() => {
    const search = new URLSearchParams(location.search);
    const hasLegacyQuery = LEGACY_QUERY_KEYS.some(key => search.has(key));
    const hasLegacyState = location.state && typeof location.state === 'object'
      && LEGACY_STATE_KEYS.some(key => key !== 'itemId' && key in location.state);
    if (!hasLegacyQuery && !hasLegacyState) return;
    writeSelection(navigation.id, 'replace', true);
  }, [
    location.search,
    location.state,
    navigation.id,
    writeSelection,
  ]);

  const selectItem = useCallback(
    (id: EntityId | null) => {
      if (id && navigation.id && String(id) !== String(navigation.id)) {
        pushSelection(id);
      } else {
        writeSelection(id);
      }
      onSelectionChange?.(id);
    },
    [navigation.id, onSelectionChange, pushSelection, writeSelection],
  );

  const clearSelection = useCallback(() => {
    if (navigation.id !== null) closingSelectionRef.current = true;
    selectItem(null);
  }, [navigation.id, selectItem]);

  return {
    selectedId: navigation.id,
    selectItem,
    openItem,
    clearSelection,
  };
}
