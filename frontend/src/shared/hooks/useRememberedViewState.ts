import {
  createContext,
  createElement,
  useCallback,
  useContext,
  useRef,
  useSyncExternalStore,
  type Dispatch,
  type ReactNode,
  type SetStateAction,
} from 'react';

const MAX_REMEMBERED_VIEW_STATES = 128;

interface RememberedViewStateStore {
  values: Map<string, unknown>;
  listeners: Map<string, Set<() => void>>;
}

function createRememberedViewStateStore(): RememberedViewStateStore {
  return {
    values: new Map<string, unknown>(),
    listeners: new Map<string, Set<() => void>>(),
  };
}

const RememberedViewStateContext = createContext<RememberedViewStateStore | null>(null);

// Persistencia entre pantallas deliberadamente desactivada. Si en el futuro se
// aprueba conservar vistas entre navegaciones, implementar un adaptador explícito
// (por ejemplo localStorage) en lugar de reactivar implícitamente este singleton:
// const applicationWideRememberedViewStates = new Map<string, unknown>();

export function RememberedViewStateScope({ children }: { children: ReactNode }) {
  const storeRef = useRef<RememberedViewStateStore | null>(null);
  if (!storeRef.current) storeRef.current = createRememberedViewStateStore();

  return createElement(
    RememberedViewStateContext.Provider,
    { value: storeRef.current },
    children,
  );
}

function rememberValue<T>(store: RememberedViewStateStore, key: string, value: T): void {
  store.values.delete(key);
  store.values.set(key, value);

  while (store.values.size > MAX_REMEMBERED_VIEW_STATES) {
    const oldestKey = store.values.keys().next().value as string | undefined;
    if (oldestKey === undefined) return;
    store.values.delete(oldestKey);
  }
}

function readRememberedValue<T>(store: RememberedViewStateStore, key: string, initialState: T | (() => T)): T {
  if (store.values.has(key)) {
    const value = store.values.get(key) as T;
    rememberValue(store, key, value);
    return value;
  }

  const value = typeof initialState === 'function'
    ? (initialState as () => T)()
    : initialState;
  rememberValue(store, key, value);
  return value;
}

function subscribeToRememberedValue(store: RememberedViewStateStore, key: string, listener: () => void): () => void {
  const listeners = store.listeners.get(key) ?? new Set<() => void>();
  listeners.add(listener);
  store.listeners.set(key, listeners);

  return () => {
    listeners.delete(listener);
    if (listeners.size === 0) store.listeners.delete(key);
  };
}

function notifyRememberedValue(store: RememberedViewStateStore, key: string): void {
  store.listeners.get(key)?.forEach(listener => listener());
}

/**
 * Conserva configuración efímera de una vista dentro de su pantalla propietaria.
 *
 * Deliberadamente no usa localStorage ni sessionStorage. Si en el futuro una
 * vista debe sobrevivir a la navegación, esa persistencia deberá incorporarse
 * mediante un adaptador explícito y con un contrato distinto.
 *
 * Está pensado para filtros, búsqueda, paginación, orden y agrupación que
 * pertenecen a un catálogo desmontado al cambiar de tab. No debe usarse para
 * borradores, diálogos ni mutaciones pendientes. La selección masiva sólo se
 * conserva cuando la pantalla lo requiere expresamente entre sus propios tabs;
 * debe permanecer dentro del scope de esa pantalla y limpiarse al ejecutar la
 * acción o invalidar el alcance mediante filtros. Si la clave cambia, el hook
 * conmuta inmediatamente a la memoria de la nueva vista; esto permite reutilizar
 * un mismo controlador entre tabs anidados.
 */
export function useRememberedViewState<T>(
  key: string,
  initialState: T | (() => T),
): [T, Dispatch<SetStateAction<T>>] {
  const scopedStore = useContext(RememberedViewStateContext);
  const localStoreRef = useRef<RememberedViewStateStore | null>(null);
  const store = scopedStore
    ?? (localStoreRef.current ??= createRememberedViewStateStore());
  const subscribe = useCallback(
    (listener: () => void) => subscribeToRememberedValue(store, key, listener),
    [key, store],
  );
  const getSnapshot = useCallback(
    () => readRememberedValue(store, key, initialState),
    [initialState, key, store],
  );
  const value = useSyncExternalStore(subscribe, getSnapshot, getSnapshot);

  const setRememberedValue = useCallback<Dispatch<SetStateAction<T>>>((nextValue) => {
    const currentValue = readRememberedValue(store, key, initialState);
    const resolvedValue = typeof nextValue === 'function'
      ? (nextValue as (current: T) => T)(currentValue)
      : nextValue;
    if (Object.is(currentValue, resolvedValue)) return;
    rememberValue(store, key, resolvedValue);
    notifyRememberedValue(store, key);
  }, [initialState, key, store]);

  return [value, setRememberedValue];
}
