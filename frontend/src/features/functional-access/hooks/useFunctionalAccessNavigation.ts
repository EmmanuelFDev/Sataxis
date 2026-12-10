import { useCallback, useEffect, useMemo, useRef } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import {
  entityNavigationStatesEqual,
  resolveEntityNavigation,
  stripEntitySelectionState,
  type EntityNavigationIntent,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { resolveModalNavigation } from '@/shared/hooks/resolveModalNavigation';

export type FunctionalAccessNavigationKey = 'technicalRoleId' | 'technicalPermissionId';
export type FunctionalAccessNavigationMode = 'view' | 'edit' | 'create';

const FUNCTIONAL_ACCESS_ID_KEYS: readonly FunctionalAccessNavigationKey[] = [
  'technicalRoleId',
  'technicalPermissionId',
];
const LEGACY_STATE_KEYS = ['viewId', 'editId', 'focusId', 'id'] as const;
const SELECTION_KEYS = [...FUNCTIONAL_ACCESS_ID_KEYS, ...LEGACY_STATE_KEYS, 'mode'] as const;

function asRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function canonicalNavigation(
  state: unknown,
  idKey: FunctionalAccessNavigationKey,
): EntityNavigationIntent<FunctionalAccessNavigationMode> | null {
  const record = asRecord(state);
  if (record.mode === 'create') return { id: null, mode: 'create' };
  const id = record[idKey];
  if (id === null || id === undefined || id === '') return null;
  return { id: String(id), mode: record.mode === 'edit' ? 'edit' : 'view' };
}

function legacyNavigation(
  state: unknown,
): EntityNavigationIntent<FunctionalAccessNavigationMode> | null {
  const legacy = resolveModalNavigation({ state });
  return legacy.mode ? legacy : null;
}

function selectionEntries(
  idKey: FunctionalAccessNavigationKey,
  id: string | null,
  mode: FunctionalAccessNavigationMode | null,
) {
  return [
    ...FUNCTIONAL_ACCESS_ID_KEYS.map((key) => [key, key === idKey ? id : null] as const),
    ...LEGACY_STATE_KEYS.map((key) => [key, null] as const),
    ['mode', mode] as const,
  ];
}

function selectionState(
  currentState: unknown,
  idKey: FunctionalAccessNavigationKey,
  id: string | null,
  mode: FunctionalAccessNavigationMode | null,
): Record<string, unknown> | null {
  const unrelated = stripEntitySelectionState(currentState, SELECTION_KEYS) ?? {};
  if (mode === 'create') return { ...unrelated, mode };
  if (id && (mode === 'view' || mode === 'edit')) {
    return { ...unrelated, [idKey]: id, mode };
  }
  return Object.keys(unrelated).length > 0 ? unrelated : null;
}

export function useFunctionalAccessNavigation(
  idKey: FunctionalAccessNavigationKey,
  { enabled = true }: { enabled?: boolean } = {},
) {
  const location = useLocation();
  const ownerPath = useRef(location.pathname);
  const currentPath = useRef(location.pathname);
  currentPath.current = location.pathname;
  const isMounted = useRef(true);
  useEffect(() => {
    isMounted.current = true;
    return () => { isMounted.current = false; };
  }, []);
  const [searchParams] = useSearchParams();
  const navigateEntity = useEntityNavigation();

  const canonicalState = useMemo(
    () => canonicalNavigation(location.state, idKey),
    [idKey, location.state],
  );
  const legacyState = useMemo(
    () => canonicalState ? null : legacyNavigation(location.state),
    [canonicalState, location.state],
  );
  const navigation = useMemo(
    () => resolveEntityNavigation<FunctionalAccessNavigationMode>(enabled ? {
      state: canonicalState,
      legacyState,
    } : {}),
    [canonicalState, enabled, legacyState],
  );
  const lastOwnedNavigation = useRef(navigation);
  if (location.pathname === ownerPath.current) lastOwnedNavigation.current = navigation;
  const writeSelection = useCallback((
    id: string | null,
    mode: FunctionalAccessNavigationMode | null,
    closeBehavior: 'back' | 'replace' = 'back',
  ) => {
    if (!enabled || !isMounted.current || currentPath.current !== ownerPath.current) return;
    const stateBase = stripEntitySelectionState(location.state, SELECTION_KEYS) ?? null;
    navigateEntity(
      {
        strategy: 'state',
        selection: selectionEntries(idKey, id, mode),
        detailHistory: {
          scope: `functional-access:${idKey}`,
          open: mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior,
        },
      },
      { state: stateBase },
    );
  }, [enabled, idKey, location.pathname, location.state, navigateEntity, navigation.mode]);

  const selectEntity = useCallback((id: string, mode: 'view' | 'edit') => {
    writeSelection(id, mode);
  }, [writeSelection]);
  const selectCreate = useCallback(
    () => {
      writeSelection(null, 'create');
    },
    [writeSelection],
  );
  const replaceSelection = useCallback((
    id: string | null,
    mode: FunctionalAccessNavigationMode | null,
  ) => {
    writeSelection(id, mode, 'replace');
  }, [writeSelection]);
  const clearSelection = useCallback(() => {
    writeSelection(null, null);
  }, [writeSelection]);

  useEffect(() => {
    if (!enabled || location.pathname !== ownerPath.current) return;
    const desiredState = selectionState(
      location.state,
      idKey,
      navigation.id === null ? null : String(navigation.id),
      navigation.mode,
    );
    const hasSelectionQuery = SELECTION_KEYS.some((key) => searchParams.has(key));
    if (!hasSelectionQuery && entityNavigationStatesEqual(location.state, desiredState)) return;

    const stateBase = stripEntitySelectionState(location.state, SELECTION_KEYS) ?? null;
    navigateEntity(
      {
        strategy: 'state',
        selection: selectionEntries(
          idKey,
          navigation.id === null ? null : String(navigation.id),
          navigation.mode,
        ),
        detailHistory: {
          scope: `functional-access:${idKey}`,
          open: navigation.mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior: 'replace',
        },
      },
      { replace: true, state: stateBase },
    );
  }, [enabled, idKey, location.pathname, location.state, navigateEntity, navigation.id, navigation.mode, searchParams]);

  return {
    navigation: location.pathname === ownerPath.current ? navigation : lastOwnedNavigation.current,
    selectEntity,
    selectCreate,
    replaceSelection,
    clearSelection,
  };
}

export default useFunctionalAccessNavigation;
