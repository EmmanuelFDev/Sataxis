import { useCallback, useEffect, useMemo } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import {
  hasEntitySelectionState,
  stripEntitySelectionState,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

const LEGACY_STATE_KEYS = [
  'viewId',
  'editId',
  'focusId',
  'itemId',
  'id',
  'mode',
] as const;

const ALL_STATE_SELECTION_KEYS = [
  'workerLogId',
  ...LEGACY_STATE_KEYS,
] as const;

function asEntityId(value: unknown): EntityId | null {
  if (typeof value === 'string' && value.trim()) return value;
  if (typeof value === 'number') return String(value);
  return null;
}

function readStateId(state: unknown, keys: readonly string[]): EntityId | null {
  if (!state || typeof state !== 'object' || Array.isArray(state)) return null;
  const candidate = state as Record<string, unknown>;
  for (const key of keys) {
    const id = asEntityId(candidate[key]);
    if (id) return id;
  }
  return null;
}

/**
 * La entrada del historial de React Router es la autoridad de la selección.
 * Los IDs en query string no se interpretan. Toda selección vive exclusivamente
 * en location.state y cada cambio crea una entrada navegable del historial.
 */
export function useWorkerLogRouteSelection() {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();

  const canonicalStateId = readStateId(location.state, ['workerLogId']);
  const legacyStateId = readStateId(location.state, LEGACY_STATE_KEYS);
  const selectedId = canonicalStateId ?? legacyStateId;
  const cleanState = useMemo(
    () => stripEntitySelectionState(location.state, ALL_STATE_SELECTION_KEYS),
    [location.state],
  );
  const hasLegacyState = hasEntitySelectionState(
    location.state,
    LEGACY_STATE_KEYS,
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
          pathname: location.pathname,
          selection: [
            ['workerLogId', id],
            ['viewId', null],
            ['editId', null],
            ['focusId', null],
            ['itemId', null],
            ['id', null],
            ['mode', null],
          ],
          preserveCurrentSearch: true,
          detailHistory: {
            scope: 'worker:log',
            open: id !== null,
            currentOpen: selectedId !== null,
            closeBehavior,
          },
        },
        { replace: forceReplace || undefined, state: cleanState ?? null },
      );
    },
    [cleanState, location.pathname, navigateEntity, selectedId],
  );

  useEffect(() => {
    writeSelection(selectedId, 'replace', true);
  }, [
    selectedId,
    writeSelection,
  ]);

  const selectLog = useCallback(
    (id: EntityId) => {
      if (id === selectedId && canonicalStateId === id && !hasLegacyState) {
        return;
      }
      writeSelection(id);
    },
    [canonicalStateId, hasLegacyState, selectedId, writeSelection],
  );

  const clearSelection = useCallback(() => {
    writeSelection(null);
  }, [writeSelection]);

  return {
    selectedId,
    selectLog,
    clearSelection,
  };
}
