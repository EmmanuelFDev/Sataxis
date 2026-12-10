import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import {
  hasEntitySelectionState,
  resolveEntityNavigation,
  stripEntitySelectionState,
  type EntityNavigationResolution,
} from '@/shared/hooks/entityNavigation';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';

export type BusinessApplicationNavigationMode = 'view' | 'edit' | 'create';

export interface BusinessApplicationNavigationState {
  applicationId: EntityId | null;
  mode: BusinessApplicationNavigationMode;
}

interface UseBusinessApplicationNavigationOptions {
  canChangeSelection?: () => boolean | Promise<boolean>;
}

const APPLICATION_LEGACY_STATE_KEYS = [
  'viewId',
  'editId',
  'focusId',
  'id',
] as const;
const APPLICATION_SELECTION_STATE_KEYS = [
  'applicationId',
  ...APPLICATION_LEGACY_STATE_KEYS,
  'mode',
] as const;

function asEntityId(value: unknown): EntityId | null {
  if (typeof value === 'string' && value.trim()) return value;
  if (typeof value === 'number') return String(value);
  return null;
}

function asMode(value: unknown): BusinessApplicationNavigationMode | null {
  return value === 'view' || value === 'edit' || value === 'create'
    ? value
    : null;
}

function asStateRecord(state: unknown): Record<string, unknown> | null {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : null;
}

function readCanonicalState(
  state: unknown,
): BusinessApplicationNavigationState | null {
  const candidate = asStateRecord(state);
  if (!candidate) return null;

  const mode = asMode(candidate.mode);
  const applicationId = asEntityId(candidate.applicationId);
  if (!mode) return null;
  if (mode === 'create') return { applicationId: null, mode };
  if (!applicationId) return null;
  return {
    applicationId,
    mode,
  };
}

function readLegacyState(
  state: unknown,
): BusinessApplicationNavigationState | null {
  const candidate = asStateRecord(state);
  if (!candidate) return null;

  const editId = asEntityId(candidate.editId);
  if (editId) return { applicationId: editId, mode: 'edit' };

  const applicationId = asEntityId(candidate.viewId)
    ?? asEntityId(candidate.focusId)
    ?? asEntityId(candidate.id);
  if (!applicationId) return null;
  return {
    applicationId,
    mode: asMode(candidate.mode) === 'edit' ? 'edit' : 'view',
  };
}

function navigationSignature(
  navigation: Pick<EntityNavigationResolution<BusinessApplicationNavigationMode>, 'id' | 'mode'>,
) {
  return `${navigation.mode ?? 'closed'}:${navigation.id ?? ''}`;
}

function selectionEntries(
  applicationId: EntityId | null,
  mode: BusinessApplicationNavigationMode | null,
): readonly (readonly [string, EntityId | string | null])[] {
  return [
    ['applicationId', mode === 'create' ? null : applicationId],
    ...APPLICATION_LEGACY_STATE_KEYS.map((key) => [key, null] as const),
    ['mode', mode],
  ];
}

export function useBusinessApplicationNavigation({
  canChangeSelection,
}: UseBusinessApplicationNavigationOptions = {}) {
  const location = useLocation();
  const ownerPath = useRef(location.pathname);
  const currentPath = useRef(location.pathname);
  currentPath.current = location.pathname;
  const isMounted = useRef(true);
  useEffect(() => {
    isMounted.current = true;
    return () => { isMounted.current = false; };
  }, []);
  const navigateEntity = useEntityNavigation();
  const guardRef = useRef(canChangeSelection);
  guardRef.current = canChangeSelection;

  const canonicalSelection = useMemo(
    () => readCanonicalState(location.state),
    [location.state],
  );
  const legacySelection = useMemo(
    () => canonicalSelection ? null : readLegacyState(location.state),
    [canonicalSelection, location.state],
  );
  const resolvedNavigation = useMemo(
    () => resolveEntityNavigation<BusinessApplicationNavigationMode>({
      state: canonicalSelection
        ? { id: canonicalSelection.applicationId, mode: canonicalSelection.mode }
        : null,
      legacyState: legacySelection
        ? { id: legacySelection.applicationId, mode: legacySelection.mode }
        : null,
    }),
    [canonicalSelection, legacySelection],
  );
  const resolvedSignature = navigationSignature(resolvedNavigation);
  const hasLegacySelectionState = useMemo(
    () => hasEntitySelectionState(
      location.state,
      APPLICATION_LEGACY_STATE_KEYS,
    ),
    [location.state],
  );

  const [navigation, setNavigation] = useState(resolvedNavigation);
  const acceptedNavigationSignature = navigationSignature(navigation);
  const acceptedSignatureRef = useRef(resolvedSignature);
  const acceptedNavigationRef = useRef(resolvedNavigation);
  const allowedSignatureRef = useRef<string | null>(null);
  const guardRequestRef = useRef(0);

  const writeSelection = useCallback((
    applicationId: EntityId | null,
    mode: BusinessApplicationNavigationMode | null,
    options: {
      closeBehavior?: 'back' | 'replace';
      replace?: boolean;
    } = {},
  ) => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return;
    const normalizedId = mode === 'create' ? null : applicationId;
    const signature = navigationSignature({ id: normalizedId, mode });
    allowedSignatureRef.current = signature;
    navigateEntity(
      {
        strategy: 'state',
        selection: selectionEntries(normalizedId, mode),
        detailHistory: {
          scope: 'business-applications:applicationId',
          open: mode !== null,
          currentOpen: resolvedNavigation.mode !== null,
          closeBehavior: options.closeBehavior,
        },
      },
      {
        replace: options.replace,
        state: stripEntitySelectionState(
          location.state,
          APPLICATION_SELECTION_STATE_KEYS,
        ) ?? null,
      },
    );
  }, [location.state, navigateEntity, resolvedNavigation.mode]);

  const requestSelection = useCallback(async (
    applicationId: EntityId | null,
    mode: BusinessApplicationNavigationMode | null,
  ): Promise<boolean> => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return false;
    const normalizedId = mode === 'create' ? null : applicationId;
    const signature = navigationSignature({ id: normalizedId, mode });
    if (signature === acceptedSignatureRef.current) return true;

    const request = ++guardRequestRef.current;
    let canChange = false;
    try {
      canChange = await Promise.resolve(guardRef.current?.() ?? true);
    } catch {
      canChange = false;
    }
    if (request !== guardRequestRef.current || !canChange
      || !isMounted.current || currentPath.current !== ownerPath.current) return false;

    writeSelection(normalizedId, mode);
    return true;
  }, [writeSelection]);

  useEffect(() => {
    if (location.pathname !== ownerPath.current) return;
    if (resolvedSignature === acceptedSignatureRef.current) {
      if (allowedSignatureRef.current === resolvedSignature) {
        allowedSignatureRef.current = null;
      }
      acceptedNavigationRef.current = resolvedNavigation;
      setNavigation(current => current.id === resolvedNavigation.id
        && current.mode === resolvedNavigation.mode
        && current.source === resolvedNavigation.source
        ? current
        : resolvedNavigation);
      return;
    }

    const request = ++guardRequestRef.current;
    const accept = () => {
      if (guardRequestRef.current !== request) return;
      acceptedSignatureRef.current = resolvedSignature;
      acceptedNavigationRef.current = resolvedNavigation;
      allowedSignatureRef.current = null;
      setNavigation(resolvedNavigation);
    };
    if (allowedSignatureRef.current === resolvedSignature) {
      accept();
      return;
    }

    let active = true;
    const reject = () => {
      if (!active || guardRequestRef.current !== request) return;
      const previous = acceptedNavigationRef.current;
      if (previous.mode) {
        // useEntityNavigation reconoce la entrada hija exacta que Back acaba
        // de retirar y la restaura con Forward, sin duplicar el historial.
        writeSelection(previous.id, previous.mode, { replace: true });
        return;
      }
      writeSelection(null, null);
    };
    void Promise.resolve(guardRef.current?.() ?? true).then(canChange => {
      if (!active || guardRequestRef.current !== request) return;
      if (canChange) accept();
      else reject();
    }, reject);
    return () => {
      active = false;
    };
  }, [
    location.pathname,
    resolvedNavigation,
    resolvedSignature,
    writeSelection,
  ]);

  useEffect(() => {
    if (location.pathname !== ownerPath.current) return;
    if (
      resolvedNavigation.source !== 'legacy-state'
      && !hasLegacySelectionState
    ) return;
    if (resolvedSignature !== acceptedNavigationSignature) return;
    writeSelection(
      resolvedNavigation.id,
      resolvedNavigation.mode,
      { closeBehavior: 'replace', replace: true },
    );
  }, [
    location.pathname,
    acceptedNavigationSignature,
    hasLegacySelectionState,
    resolvedNavigation,
    resolvedSignature,
    writeSelection,
  ]);

  const selectApplication = useCallback((
    applicationId: EntityId,
    mode: Exclude<BusinessApplicationNavigationMode, 'create'> = 'view',
  ) => {
    return requestSelection(applicationId, mode);
  }, [requestSelection]);

  const createApplication = useCallback(() => {
    return requestSelection(null, 'create');
  }, [requestSelection]);

  const clearSelection = useCallback((force = false) => {
    if (!isMounted.current || currentPath.current !== ownerPath.current) return Promise.resolve(false);
    if (force) {
      // El guardado aceptado ya consumió el borrador; no volver a pedir descarte.
      ++guardRequestRef.current;
      acceptedNavigationRef.current = { ...acceptedNavigationRef.current, id: null, mode: null };
      writeSelection(null, null);
      return Promise.resolve(true);
    }
    return requestSelection(null, null);
  }, [requestSelection, writeSelection]);

  const setEditing = useCallback((editing: boolean, applicationId: EntityId) => {
    const current = acceptedNavigationRef.current;
    if (allowedSignatureRef.current === navigationSignature({ id: null, mode: null })
      || (current.mode !== 'view' && current.mode !== 'edit')
      || String(current.id) !== String(applicationId)) return Promise.resolve(false);
    return requestSelection(applicationId, editing ? 'edit' : 'view');
  }, [requestSelection]);

  return {
    navigation,
    selectApplication,
    createApplication,
    clearSelection,
    setEditing,
  };
}
