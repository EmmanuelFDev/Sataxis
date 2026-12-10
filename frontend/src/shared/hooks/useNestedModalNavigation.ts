import { useCallback, useMemo } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';

export const NESTED_MODAL_NAVIGATION_STATE_KEY = '__nestedModalNavigation';

export type NestedModalNavigationMode = 'view' | 'edit';

interface NestedModalNavigationEntry<T> {
  scope: string;
  id: string;
  mode: NestedModalNavigationMode;
  item: T;
  parent?: NestedModalNavigationEntry<unknown>;
}

function asStateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object'
    ? { ...(state as Record<string, unknown>) }
    : {};
}

function readTopEntry(state: unknown): NestedModalNavigationEntry<unknown> | null {
  const candidate = asStateRecord(state)[NESTED_MODAL_NAVIGATION_STATE_KEY];
  if (!candidate || typeof candidate !== 'object') return null;

  const entry = candidate as Partial<NestedModalNavigationEntry<unknown>>;
  if (
    typeof entry.scope !== 'string'
    || typeof entry.id !== 'string'
    || (entry.mode !== 'view' && entry.mode !== 'edit')
    || !entry.item
  ) return null;

  return entry as NestedModalNavigationEntry<unknown>;
}

function readEntry<T>(state: unknown, scope: string): NestedModalNavigationEntry<T> | null {
  let entry = readTopEntry(state);
  while (entry) {
    if (entry.scope === scope) return entry as NestedModalNavigationEntry<T>;
    entry = entry.parent ?? null;
  }
  return null;
}

/**
 * Mantiene un modal hijo en una entrada propia del historial sin reemplazar la
 * selección del formulario padre. Cerrar por UI y pulsar Atrás consumen la
 * misma entrada; Adelante puede restaurar el hijo con el ítem que lo originó.
 */
export function useNestedModalNavigation<T extends { id: EntityId }>(scope: string) {
  const location = useLocation();
  const navigate = useNavigate();
  const entry = useMemo(
    () => readEntry<T>(location.state, scope),
    [location.state, scope],
  );

  const open = useCallback((item: T, mode: NestedModalNavigationMode) => {
    const currentState = asStateRecord(location.state);
    const currentTopEntry = readTopEntry(currentState);
    const replacesCurrentLevel = currentTopEntry?.scope === scope;
    navigate(
      {
        pathname: location.pathname,
        search: location.search,
        hash: location.hash,
      },
      {
        replace: replacesCurrentLevel,
        state: {
          ...currentState,
          [NESTED_MODAL_NAVIGATION_STATE_KEY]: {
            scope,
            id: String(item.id),
            mode,
            item,
            parent: replacesCurrentLevel ? currentTopEntry?.parent : currentTopEntry ?? undefined,
          } satisfies NestedModalNavigationEntry<T>,
        },
      },
    );
  }, [location.hash, location.pathname, location.search, location.state, navigate, scope]);

  const openView = useCallback((item: T) => open(item, 'view'), [open]);
  const openEdit = useCallback((item: T) => open(item, 'edit'), [open]);

  const close = useCallback(() => {
    if (entry) {
      navigate(-1);
      return;
    }

    const nextState = asStateRecord(location.state);
    delete nextState[NESTED_MODAL_NAVIGATION_STATE_KEY];
    navigate(
      {
        pathname: location.pathname,
        search: location.search,
        hash: location.hash,
      },
      { replace: true, state: Object.keys(nextState).length > 0 ? nextState : null },
    );
  }, [entry, location.hash, location.pathname, location.search, location.state, navigate]);

  return {
    selectedItem: entry?.item ?? null,
    mode: entry?.mode ?? null,
    isViewing: entry?.mode === 'view',
    isEditing: entry?.mode === 'edit',
    openView,
    openEdit,
    close,
  } as const;
}
