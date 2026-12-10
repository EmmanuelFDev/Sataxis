import type { EntityId } from '@/shared/entityId';

export type EntityNavigationSource =
  | 'route'
  | 'state'
  | 'legacy-state'
  | null;

export interface EntityNavigationIntent<TMode extends string> {
  id: EntityId | null;
  mode: TMode | null;
}

export interface EntityNavigationResolution<TMode extends string>
  extends EntityNavigationIntent<TMode> {
  source: EntityNavigationSource;
}

export interface ResolveEntityNavigationOptions<TMode extends string> {
  route?: EntityNavigationIntent<TMode> | null;
  state?: EntityNavigationIntent<TMode> | null;
  legacyState?: EntityNavigationIntent<TMode> | null;
}

export function resolveEntityNavigation<TMode extends string>({
  route,
  state,
  legacyState,
}: ResolveEntityNavigationOptions<TMode>): EntityNavigationResolution<TMode> {
  if (route?.mode) return { ...route, source: 'route' };
  if (state?.mode) return { ...state, source: 'state' };
  if (legacyState?.mode) return { ...legacyState, source: 'legacy-state' };
  return { id: null, mode: null, source: null };
}

export type EntityNavigationStateValue =
  | EntityId
  | string
  | number
  | boolean
  | null
  | undefined;
export type EntityNavigationStateEntry = readonly [
  key: string,
  value: EntityNavigationStateValue,
];

export interface StateEntityNavigationTarget {
  strategy: 'state';
  pathname?: string;
  selection: readonly EntityNavigationStateEntry[];
  preserveCurrentSearch?: boolean;
  /**
   * Mantiene como máximo una entrada hija para el detalle del catálogo.
   * La primera apertura hace push, los cambios posteriores replace y el cierre
   * vuelve a la entrada base. Selecciones recibidas desde otra pantalla no se
   * apropian de su entrada y se cierran con replace.
   */
  detailHistory?: {
    scope: string;
    open: boolean;
    currentOpen: boolean;
    closeBehavior?: 'back' | 'replace';
  };
}

export const ENTITY_DETAIL_HISTORY_STATE_KEY = '__entityDetailHistoryScope';

export function readEntityDetailHistoryScope(state: unknown): string | null {
  if (!state || typeof state !== 'object' || Array.isArray(state)) return null;
  const value = (state as Record<string, unknown>)[ENTITY_DETAIL_HISTORY_STATE_KEY];
  return typeof value === 'string' && value.trim() ? value : null;
}

export interface RouteEntityNavigationTarget {
  strategy: 'route';
  pathname: string;
  preserveCurrentSearch?: boolean;
}

export type EntityNavigationTarget =
  | StateEntityNavigationTarget
  | RouteEntityNavigationTarget;

export interface EntityNavigationLocation {
  pathname: string;
  search: string;
  hash?: string;
}

export function hasEntitySelectionState(
  state: unknown,
  keys: readonly string[],
): boolean {
  if (!state || typeof state !== 'object' || Array.isArray(state)) return false;
  return keys.some((key) => Object.prototype.hasOwnProperty.call(state, key));
}

export function stripEntitySelectionState(
  state: unknown,
  keys: readonly string[],
): Record<string, unknown> | undefined {
  if (!state || typeof state !== 'object' || Array.isArray(state)) return undefined;

  const nextState = { ...(state as Record<string, unknown>) };
  for (const key of keys) delete nextState[key];
  return Object.keys(nextState).length > 0 ? nextState : undefined;
}

function selectionEntries(
  target: EntityNavigationTarget,
): readonly EntityNavigationStateEntry[] {
  if (target.strategy === 'state') return target.selection;
  return [];
}

export function createEntityNavigationState(
  currentState: unknown,
  target: EntityNavigationTarget,
): Record<string, unknown> | undefined {
  if (target.strategy === 'route') {
    if (!currentState || typeof currentState !== 'object' || Array.isArray(currentState)) {
      return undefined;
    }
    return { ...(currentState as Record<string, unknown>) };
  }

  const nextState =
    currentState && typeof currentState === 'object' && !Array.isArray(currentState)
      ? { ...(currentState as Record<string, unknown>) }
      : {};

  for (const [key, value] of selectionEntries(target)) {
    if (value === null || value === undefined || value === '') {
      delete nextState[key];
    } else {
      nextState[key] = value;
    }
  }

  return Object.keys(nextState).length > 0 ? nextState : undefined;
}

export function entityNavigationStatesEqual(left: unknown, right: unknown): boolean {
  if (left === right) return true;
  if (
    !left ||
    !right ||
    typeof left !== 'object' ||
    typeof right !== 'object' ||
    Array.isArray(left) ||
    Array.isArray(right)
  ) {
    return false;
  }

  const leftRecord = left as Record<string, unknown>;
  const rightRecord = right as Record<string, unknown>;
  const leftKeys = Object.keys(leftRecord);
  const rightKeys = Object.keys(rightRecord);
  return (
    leftKeys.length === rightKeys.length &&
    leftKeys.every((key) => Object.prototype.hasOwnProperty.call(rightRecord, key) && leftRecord[key] === rightRecord[key])
  );
}

export function createEntityNavigationTarget(
  current: EntityNavigationLocation,
  target: EntityNavigationTarget,
): EntityNavigationLocation {
  const pathname = target.pathname ?? current.pathname;
  const preserveCurrentSearch =
    target.preserveCurrentSearch ?? pathname === current.pathname;
  const searchParams = new URLSearchParams(
    preserveCurrentSearch ? current.search : '',
  );

  if (target.strategy === 'state') {
    // Las claves de selección pertenecen a history.state. Si la entrada llegó
    // desde un deep link legacy, se retiran de la URL al normalizarla.
    for (const [key] of selectionEntries(target)) searchParams.delete(key);
  }

  const search = searchParams.toString();
  return {
    pathname,
    search: search ? `?${search}` : '',
    hash: pathname === current.pathname ? current.hash : undefined,
  };
}
