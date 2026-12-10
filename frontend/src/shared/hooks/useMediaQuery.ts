import { useCallback, useSyncExternalStore } from 'react';

const subscribeOnServer = () => () => undefined;

/**
 * Fuente reactiva y reutilizable para breakpoints controlados desde JavaScript.
 * Mantiene la lectura de `matchMedia` fuera de los componentes de presentacion
 * y devuelve `false` durante el renderizado sin DOM.
 */
export function useMediaQuery(query: string): boolean {
  const subscribe = useCallback((onStoreChange: () => void) => {
    if (typeof window === 'undefined') {
      return subscribeOnServer();
    }

    const mediaQuery = window.matchMedia(query);
    mediaQuery.addEventListener('change', onStoreChange);

    return () => mediaQuery.removeEventListener('change', onStoreChange);
  }, [query]);

  const getSnapshot = useCallback(
    () => typeof window !== 'undefined' && window.matchMedia(query).matches,
    [query]
  );

  return useSyncExternalStore(subscribe, getSnapshot, () => false);
}
