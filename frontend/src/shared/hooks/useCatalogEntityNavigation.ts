import { useCallback, useEffect, useMemo, useRef } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import {
  hasEntitySelectionState,
  resolveEntityNavigation,
  type EntityNavigationIntent,
} from './entityNavigation';
import { useEntityNavigation } from './useEntityNavigation';

export const CATALOG_ENTITY_ID_KEYS = [
  'accountId',
  'personId',
  'positionId',
  'laborRoleId',
  'costCenterId',
  'responsibleId',
  'businessProcessId',
  'sysUserId',
  'sysRoleId',
  'sysGroupId',
  'organizationUnitTypeId',
  'organizationUnitId',
  'technicalPlatformId',
  'actionGovernancePolicyId',
  'accessGovernancePolicyId',
  'sodRuleId',
  'orgTreeNodeId',
  'reportRunId',
  'reportDefinitionId',
] as const;

export type CatalogEntityNavigationKey = typeof CATALOG_ENTITY_ID_KEYS[number];
export type CatalogEntityNavigationMode = 'view' | 'edit';

const LEGACY_SELECTION_KEYS = [
  'selected',
  'view',
  'viewId',
  'editId',
  'focusId',
  'itemId',
  'id',
] as const;
const SELECTION_STATE_KEYS = [
  ...CATALOG_ENTITY_ID_KEYS,
  ...LEGACY_SELECTION_KEYS,
  'mode',
] as const;

function asStateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function canonicalStateNavigation(
  state: unknown,
  idKey: CatalogEntityNavigationKey,
): EntityNavigationIntent<CatalogEntityNavigationMode> | null {
  const record = asStateRecord(state);
  const id = record[idKey];
  if (!id) return null;
  return {
    id: String(id),
    mode: record.mode === 'edit' ? 'edit' : 'view',
  };
}

function legacyStateNavigation(
  state: unknown,
): EntityNavigationIntent<CatalogEntityNavigationMode> | null {
  const record = asStateRecord(state);
  const editId = record.editId;
  if (editId) return { id: String(editId), mode: 'edit' };

  const viewId = record.viewId ?? record.focusId ?? record.itemId;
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
  idKey: CatalogEntityNavigationKey,
): boolean {
  return hasEntitySelectionState(state, LEGACY_SELECTION_KEYS)
    || CATALOG_ENTITY_ID_KEYS.some((key) => (
      key !== idKey && hasEntitySelectionState(state, [key])
    ));
}

/**
 * Mantiene la selección de catálogos exclusivamente en `location.state`.
 * Los IDs recibidos por query string son inertes: se eliminan con replace sin
 * convertirse en una selección. El resto de los filtros de la URL se conserva.
 */
export function useCatalogEntityNavigation(idKey: CatalogEntityNavigationKey) {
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
    () => resolveEntityNavigation<CatalogEntityNavigationMode>({
      state: canonicalState,
      legacyState,
    }),
    [canonicalState, legacyState],
  );
  const lastOwnedNavigation = useRef(navigation);
  if (location.pathname === ownerPath.current) lastOwnedNavigation.current = navigation;
  const createSelection = useCallback((
    id: string | null,
    mode: CatalogEntityNavigationMode | null,
  ) => [
    ...CATALOG_ENTITY_ID_KEYS.map((key) => (
      [key, key === idKey ? id : null] as const
    )),
    ['mode', mode] as const,
    ...LEGACY_SELECTION_KEYS.map((key) => [key, null] as const),
  ], [idKey]);

  const writeSelection = useCallback((
    id: string | null,
    mode: CatalogEntityNavigationMode | null,
    closeBehavior: 'back' | 'replace' = 'back',
  ) => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return;
    navigateEntity(
      {
        strategy: 'state',
        selection: createSelection(id, mode),
        detailHistory: {
          scope: `catalog:${idKey}`,
          open: mode !== null,
          currentOpen: navigation.mode !== null,
          closeBehavior,
        },
      },
      closeBehavior === 'replace' ? { replace: true } : undefined,
    );
  }, [createSelection, idKey, location.pathname, navigateEntity, navigation.mode]);

  const selectEntity = useCallback((id: string, mode: 'view' | 'edit') => {
    writeSelection(id, mode);
  }, [writeSelection]);

  const replaceSelection = useCallback((
    id: string | null,
    mode: CatalogEntityNavigationMode | null,
  ) => {
    writeSelection(id, mode, 'replace');
  }, [writeSelection]);

  const clearSelection = useCallback(() => {
    writeSelection(null, null);
  }, [writeSelection]);

  useEffect(() => {
    // El catálogo puede recibir el cambio de Location antes de desmontarse.
    // Su normalizador no es dueño de la selección de la pantalla de destino.
    if (location.pathname !== ownerPath.current) return;
    const hasSelectionQuery = searchParams.has('mode')
      || CATALOG_ENTITY_ID_KEYS.some((key) => searchParams.has(key))
      || LEGACY_SELECTION_KEYS.some((key) => searchParams.has(key));
    const needsStateNormalization = navigation.source === 'legacy-state'
      || hasNonCanonicalSelectionState(location.state, idKey);

    if (!navigation.mode) {
      if (
        hasSelectionQuery
        || hasEntitySelectionState(location.state, SELECTION_STATE_KEYS)
      ) {
        clearSelection();
      }
      return;
    }

    if (!hasSelectionQuery && !needsStateNormalization) return;
    replaceSelection(
      navigation.id === null ? null : String(navigation.id),
      navigation.mode,
    );
  }, [
    clearSelection,
    idKey,
    location.state,
    location.pathname,
    navigation.id,
    navigation.mode,
    navigation.source,
    replaceSelection,
    searchParams,
  ]);

  return {
    navigation: location.pathname === ownerPath.current ? navigation : lastOwnedNavigation.current,
    selectEntity,
    replaceSelection,
    clearSelection,
  };
}
