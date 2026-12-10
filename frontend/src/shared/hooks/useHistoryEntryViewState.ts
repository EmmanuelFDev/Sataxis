import { useCallback, useContext, useRef, useState, type Dispatch, type SetStateAction } from 'react';
import { UNSAFE_LocationContext, UNSAFE_NavigationContext } from 'react-router-dom';
import { BrowserHistoryBackContext } from './BrowserHistoryDirectionProvider';

const snapshots = new WeakMap<object, Map<string, unknown>>();
const maximumSnapshots = 256;

/** Contexto de consulta de una entrada del historial. Nunca guardar borradores ni entidades. */
export function useHistoryEntryViewState<T>(
  name: string, initial: T | (() => T), enabled = true, restoreOnlyOnBack = false,
): [T, Dispatch<SetStateAction<T>>] {
  // Los paneles también se usan fuera de Router; allí conservan sólo estado local.
  const route = useContext(UNSAFE_LocationContext);
  const navigation = useContext(UNSAFE_NavigationContext);
  const navigatingBack = useContext(BrowserHistoryBackContext);
  const canRestore = !restoreOnlyOnBack || navigatingBack;
  const pathname = route?.location.pathname;
  const stores = navigation?.navigator;
  const cache = stores ? snapshots.get(stores) ?? new Map<string, unknown>() : null;
  if (stores && cache && !snapshots.has(stores)) snapshots.set(stores, cache);
  const key = enabled && route
    ? `${route.location.pathname}|${route.location.key}|${name}` : null;
  const activeEntry = useRef({ key, name, pathname });
  activeEntry.current = { key, name, pathname };
  const [state, setState] = useState(() => ({ key, name, pathname, value: canRestore && key && cache?.has(key)
    ? cache.get(key) as T : typeof initial === 'function' ? (initial as () => T)() : initial }));
  let current = state;
  if ((key && key !== state.key) || (restoreOnlyOnBack && name !== state.name)) {
    current = { key, name, pathname, value: canRestore && key && cache?.has(key) ? cache.get(key) as T
      : !restoreOnlyOnBack && state.name === name && state.pathname === pathname && route?.navigationType !== 'POP' ? state.value
        : typeof initial === 'function' ? (initial as () => T)() : initial };
    setState(current);
  }
  if (key && cache) {
    cache.delete(key); cache.set(key, current.value);
    while (cache.size > maximumSnapshots) cache.delete(cache.keys().next().value!);
  }
  const setValue = useCallback<Dispatch<SetStateAction<T>>>((next) => {
    setState(previous => {
      // Un callback de una consulta anterior no puede modificar la entrada nueva.
      if (activeEntry.current.key !== key || activeEntry.current.name !== name || activeEntry.current.pathname !== pathname) return previous;
      const value = typeof next === 'function' ? (next as (value: T) => T)(previous.value) : next;
      if (key && cache) cache.set(key, value);
      return Object.is(value, previous.value) ? previous : { key, name, pathname, value };
    });
  }, [cache, key, name, pathname]);
  return [current.value, setValue];
}
