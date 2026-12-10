import { useCallback, useEffect, useMemo, useRef } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import {
  hasEntitySelectionState,
  resolveEntityNavigation,
  type EntityNavigationIntent,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

export type ConnectorEntityNavigationKey = 'connectorId' | 'technicalConnectionId';
export type ConnectorEntityNavigationMode = 'view' | 'edit' | 'create';

const CONNECTOR_QUERY_KEYS: readonly ConnectorEntityNavigationKey[] = [
  'connectorId',
  'technicalConnectionId',
];
const CONNECTOR_LEGACY_QUERY_KEYS = [
  'selected',
  'view',
  'viewId',
  'editId',
  'focusId',
  'id',
] as const;
const CONNECTOR_SELECTION_STATE_KEYS = [
  ...CONNECTOR_LEGACY_QUERY_KEYS,
  'mode',
  ...CONNECTOR_QUERY_KEYS,
  'connectorRunId',
] as const;

function asStateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function canonicalStateNavigation(
  state: unknown,
  queryKey: ConnectorEntityNavigationKey,
): EntityNavigationIntent<ConnectorEntityNavigationMode> | null {
  const record = asStateRecord(state);
  if (record.mode === 'create') return { id: null, mode: 'create' };
  if (record.mode !== 'view' && record.mode !== 'edit') return null;

  const id = record[queryKey];
  if (!id) return null;
  return {
    id: String(id),
    mode: record.mode === 'edit' ? 'edit' : 'view',
  };
}

function legacyStateNavigation(
  state: unknown,
): EntityNavigationIntent<ConnectorEntityNavigationMode> | null {
  const record = asStateRecord(state);
  const editId = record.editId;
  if (editId) return { id: String(editId), mode: 'edit' };

  const viewId = record.viewId ?? record.focusId;
  if (viewId) return { id: String(viewId), mode: 'view' };

  const selected = record.selected ?? record.id;
  if (!selected) return null;
  return {
    id: String(selected),
    mode: record.mode === 'edit' ? 'edit' : 'view',
  };
}

function hasNonCanonicalSelectionState(
  state: unknown,
  queryKey: ConnectorEntityNavigationKey,
): boolean {
  const otherQueryKey = CONNECTOR_QUERY_KEYS.find((key) => key !== queryKey);
  return hasEntitySelectionState(state, CONNECTOR_LEGACY_QUERY_KEYS)
    || Boolean(otherQueryKey && hasEntitySelectionState(state, [otherQueryKey]));
}

export function useConnectorEntityNavigation(queryKey: ConnectorEntityNavigationKey) {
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
    () => canonicalStateNavigation(location.state, queryKey),
    [location.state, queryKey],
  );
  const legacyState = useMemo(
    () => canonicalState ? null : legacyStateNavigation(location.state),
    [canonicalState, location.state],
  );
  const navigation = useMemo(() => resolveEntityNavigation<ConnectorEntityNavigationMode>({
    state: canonicalState,
    legacyState,
  }), [canonicalState, legacyState]);
  const lastOwnedNavigation = useRef(navigation);
  if (location.pathname === ownerPath.current) lastOwnedNavigation.current = navigation;

  const createSelection = useCallback((
    id: string | null,
    mode: ConnectorEntityNavigationMode | null,
  ) => [
    ...CONNECTOR_QUERY_KEYS.map((key) => [key, key === queryKey ? id : null] as const),
    ['mode', mode] as const,
    ['connectorRunId', null] as const,
    ...CONNECTOR_LEGACY_QUERY_KEYS.map((key) => [key, null] as const),
  ], [queryKey]);

  const writeSelection = useCallback((
    id: string | null,
    mode: ConnectorEntityNavigationMode | null,
    closeBehavior: 'back' | 'replace' = 'back',
  ) => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return;
    navigateEntity(
      {
        strategy: 'state',
        selection: createSelection(id, mode),
        detailHistory: {
          scope: `connectors:${queryKey}`,
          open: mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior,
        },
      },
      closeBehavior === 'replace' ? { replace: true } : undefined,
    );
  }, [createSelection, location.pathname, navigateEntity, navigation.mode, queryKey]);

  const selectEntity = useCallback((id: string, mode: 'view' | 'edit') => {
    writeSelection(id, mode);
  }, [writeSelection]);

  const selectCreate = useCallback(() => {
    writeSelection(null, 'create');
  }, [writeSelection]);

  const replaceSelection = useCallback((
    id: string | null,
    mode: ConnectorEntityNavigationMode | null,
  ) => {
    writeSelection(id, mode, 'replace');
  }, [writeSelection]);

  const clearSelection = useCallback(() => {
    writeSelection(null, null);
  }, [writeSelection]);

  useEffect(() => {
    if (location.pathname !== ownerPath.current) return;
    const hasSelectionQuery = searchParams.has('mode')
      || CONNECTOR_QUERY_KEYS.some((key) => searchParams.has(key))
      || CONNECTOR_LEGACY_QUERY_KEYS.some((key) => searchParams.has(key));
    const needsStateNormalization = navigation.source === 'legacy-state'
      || hasNonCanonicalSelectionState(location.state, queryKey);
    if (!navigation.mode) {
      if (hasSelectionQuery
        || hasEntitySelectionState(location.state, CONNECTOR_SELECTION_STATE_KEYS)) {
        clearSelection();
      }
      return;
    }
    if (!hasSelectionQuery && !needsStateNormalization) return;

    replaceSelection(
      navigation.id === null ? null : String(navigation.id),
      navigation.mode,
    );
  }, [clearSelection, location.pathname, location.state, navigation.id, navigation.mode, navigation.source, queryKey, replaceSelection, searchParams]);

  return {
    navigation: location.pathname === ownerPath.current ? navigation : lastOwnedNavigation.current,
    selectEntity,
    selectCreate,
    replaceSelection,
    clearSelection,
  };
}
