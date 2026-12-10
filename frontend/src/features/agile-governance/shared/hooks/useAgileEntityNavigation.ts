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

export type AgileEntityNavigationKey =
  | 'tribeId'
  | 'squadId'
  | 'chapterId'
  | 'guildId'
  | 'agileRoleId'
  | 'roleConfigurationId'
  | 'agileNodeId';

export type AgileEntityNavigationMode = 'view' | 'edit' | 'create';

const AGILE_ENTITY_STATE_KEYS: readonly AgileEntityNavigationKey[] = [
  'tribeId',
  'squadId',
  'chapterId',
  'guildId',
  'agileRoleId',
  'roleConfigurationId',
  'agileNodeId',
];
const AGILE_LEGACY_STATE_KEYS = ['viewId', 'editId', 'focusId', 'id'] as const;
const AGILE_SELECTION_STATE_KEYS = [
  ...AGILE_ENTITY_STATE_KEYS,
  ...AGILE_LEGACY_STATE_KEYS,
  'mode',
] as const;

function asStateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function canonicalStateNavigation(
  state: unknown,
  idKey: AgileEntityNavigationKey,
): EntityNavigationIntent<AgileEntityNavigationMode> | null {
  const record = asStateRecord(state);
  if (record.mode === 'create') return { id: null, mode: 'create' };

  const id = record[idKey];
  if (id === null || id === undefined || id === '') return null;
  return {
    id: String(id),
    mode: record.mode === 'edit' ? 'edit' : 'view',
  };
}

function legacyStateNavigation(
  state: unknown,
): EntityNavigationIntent<AgileEntityNavigationMode> | null {
  const legacy = resolveModalNavigation({ state });
  return legacy.mode ? legacy : null;
}

function createSelectionState(
  currentState: unknown,
  idKey: AgileEntityNavigationKey,
  id: string | null,
  mode: AgileEntityNavigationMode | null,
): Record<string, unknown> | null {
  const unrelatedState = stripEntitySelectionState(
    currentState,
    AGILE_SELECTION_STATE_KEYS,
  ) ?? {};

  if (mode === 'create') return { ...unrelatedState, mode };
  if (id && (mode === 'view' || mode === 'edit')) {
    return { ...unrelatedState, [idKey]: id, mode };
  }
  return Object.keys(unrelatedState).length > 0 ? unrelatedState : null;
}

function createSelectionEntries(
  idKey: AgileEntityNavigationKey,
  id: string | null,
  mode: AgileEntityNavigationMode | null,
) {
  return [
    ...AGILE_ENTITY_STATE_KEYS.map((key) => [key, key === idKey ? id : null] as const),
    ...AGILE_LEGACY_STATE_KEYS.map((key) => [key, null] as const),
    ['mode', mode] as const,
  ];
}

/**
 * La entrada de history es la única autoridad para la selección Agile.
 * Los IDs presentes en query string son deliberadamente inertes.
 */
export function useAgileEntityNavigation(idKey: AgileEntityNavigationKey) {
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
    () => canonicalStateNavigation(location.state, idKey),
    [idKey, location.state],
  );
  const legacyState = useMemo(
    () => canonicalState ? null : legacyStateNavigation(location.state),
    [canonicalState, location.state],
  );
  const navigation = useMemo(
    () => resolveEntityNavigation<AgileEntityNavigationMode>({
      state: canonicalState,
      legacyState,
    }),
    [canonicalState, legacyState],
  );
  const lastOwnedNavigation = useRef(navigation);
  if (location.pathname === ownerPath.current) lastOwnedNavigation.current = navigation;
  const writeSelection = useCallback((
    id: string | null,
    mode: AgileEntityNavigationMode | null,
    closeBehavior: 'back' | 'replace' = 'back',
  ) => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return;
    const stateBase = stripEntitySelectionState(
      location.state,
      AGILE_SELECTION_STATE_KEYS,
    ) ?? null;
    navigateEntity(
      {
        strategy: 'state',
        selection: createSelectionEntries(idKey, id, mode),
        detailHistory: {
          scope: `agile:${idKey}`,
          open: mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior,
        },
      },
      { state: stateBase },
    );
  }, [idKey, location.pathname, location.state, navigateEntity, navigation.mode]);

  const selectEntity = useCallback((id: string, mode: 'view' | 'edit') => {
    writeSelection(id, mode);
  }, [writeSelection]);

  const selectCreate = useCallback(() => {
    writeSelection(null, 'create');
  }, [writeSelection]);

  const replaceSelection = useCallback((
    id: string | null,
    mode: AgileEntityNavigationMode | null,
  ) => {
    writeSelection(id, mode, 'replace');
  }, [writeSelection]);

  const clearSelection = useCallback(() => {
    writeSelection(null, null);
  }, [writeSelection]);

  useEffect(() => {
    if (location.pathname !== ownerPath.current) return;
    const desiredState = createSelectionState(
      location.state,
      idKey,
      navigation.id === null ? null : String(navigation.id),
      navigation.mode,
    );
    const hasSelectionQuery = AGILE_SELECTION_STATE_KEYS.some((key) => searchParams.has(key));
    if (
      !hasSelectionQuery
      && entityNavigationStatesEqual(location.state, desiredState)
    ) return;
    const stateBase = stripEntitySelectionState(
      location.state,
      AGILE_SELECTION_STATE_KEYS,
    ) ?? null;
    navigateEntity(
      {
        strategy: 'state',
        selection: createSelectionEntries(
          idKey,
          navigation.id === null ? null : String(navigation.id),
          navigation.mode,
        ),
        detailHistory: {
          scope: `agile:${idKey}`,
          open: navigation.mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior: 'replace',
        },
      },
      { replace: true, state: stateBase },
    );
  }, [idKey, location.pathname, location.state, navigateEntity, navigation.id, navigation.mode, searchParams]);

  return {
    navigation: location.pathname === ownerPath.current ? navigation : lastOwnedNavigation.current,
    selectEntity,
    selectCreate,
    replaceSelection,
    clearSelection,
  };
}
