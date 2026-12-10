import { useCallback, useEffect, useRef } from 'react';
import {
  useLocation,
  useNavigate,
  type NavigateOptions,
} from 'react-router-dom';
import {
  createEntityNavigationState,
  createEntityNavigationTarget,
  ENTITY_DETAIL_HISTORY_STATE_KEY,
  entityNavigationStatesEqual,
  readEntityDetailHistoryScope,
  type EntityNavigationTarget,
} from './entityNavigation';

export function useEntityNavigation() {
  const location = useLocation();
  const navigate = useNavigate();
  const isMounted = useRef(true);
  useEffect(() => {
    isMounted.current = true;
    return () => { isMounted.current = false; };
  }, []);
  const locationDetailScope = readEntityDetailHistoryScope(location.state);
  const detailScopeRef = useRef(locationDetailScope);
  const pendingBackScopeRef = useRef<string | null>(null);
  const previousDetailScopeRef = useRef(locationDetailScope);
  const previousDetailStateRef = useRef<unknown>(location.state);
  const poppedDetailRef = useRef<{ scope: string; state: unknown } | null>(null);

  if (
    previousDetailScopeRef.current
    && previousDetailScopeRef.current !== locationDetailScope
  ) {
    // Back de una ficha anidada vuelve a otra entrada de detalle (la unidad).
    // Conservar la hija permite restaurarla sin reemplazar la entrada padre.
    poppedDetailRef.current = {
      scope: previousDetailScopeRef.current,
      state: previousDetailStateRef.current,
    };
  } else if (locationDetailScope && poppedDetailRef.current?.scope === locationDetailScope) {
    // Un render adicional del padre no consume la hija que el guard puede restaurar.
    poppedDetailRef.current = null;
  }
  previousDetailStateRef.current = location.state;
  previousDetailScopeRef.current = locationDetailScope;
  detailScopeRef.current = locationDetailScope;
  if (
    pendingBackScopeRef.current
    && pendingBackScopeRef.current !== locationDetailScope
  ) {
    pendingBackScopeRef.current = null;
  }

  return useCallback(
    (target: EntityNavigationTarget, options?: NavigateOptions) => {
      if (!isMounted.current) return;
      const hasStateOverride = options
        ? Object.prototype.hasOwnProperty.call(options, 'state')
        : false;
      const destination = createEntityNavigationTarget(
        {
          pathname: location.pathname,
          search: location.search,
          hash: location.hash,
        },
        target,
      );
      const staysOnCurrentPage = destination.pathname === location.pathname;
      const detailHistory = target.strategy === 'state'
        ? target.detailHistory
        : undefined;
      const ownsDetailEntry = Boolean(
        detailHistory
        && staysOnCurrentPage
        && detailScopeRef.current === detailHistory.scope,
      );

      if (
        detailHistory
        && !detailHistory.open
        && pendingBackScopeRef.current === detailHistory.scope
      ) {
        return;
      }

      if (
        detailHistory
        && !detailHistory.open
        && ownsDetailEntry
        && detailHistory.closeBehavior !== 'replace'
      ) {
        pendingBackScopeRef.current = detailHistory.scope;
        detailScopeRef.current = null;
        navigate(-1);
        return;
      }
      // Cada entrada del historial es dueña de la selección de su pantalla.
      // Al navegar dentro del catálogo preservamos su estado; al cambiar de
      // página empezamos desde un estado limpio para no filtrar IDs ajenos.
      const stateBase = hasStateOverride
        ? options?.state
        : staysOnCurrentPage
          ? location.state
          : undefined;
      let destinationState =
        target.strategy === 'route'
          ? (hasStateOverride ? options?.state : undefined)
          : createEntityNavigationState(stateBase, target);

      let replace = options?.replace;
      let restorePoppedDetail = false;
      if (detailHistory) {
        const nextState = destinationState
          && typeof destinationState === 'object'
          && !Array.isArray(destinationState)
          ? { ...(destinationState as Record<string, unknown>) }
          : {};

        if (detailHistory.open) {
          const shouldOwnDetailEntry = staysOnCurrentPage
            && (ownsDetailEntry || !detailHistory.currentOpen);
          if (shouldOwnDetailEntry) {
            nextState[ENTITY_DETAIL_HISTORY_STATE_KEY] = detailHistory.scope;
            detailScopeRef.current = detailHistory.scope;
          } else {
            delete nextState[ENTITY_DETAIL_HISTORY_STATE_KEY];
            detailScopeRef.current = null;
          }
          if (staysOnCurrentPage) {
            replace = Boolean(
              options?.replace
              || detailHistory.currentOpen
              || ownsDetailEntry,
            );
          }
          const poppedDetail = poppedDetailRef.current;
          restorePoppedDetail = Boolean(
            staysOnCurrentPage
            && options?.replace
            && poppedDetail?.scope === detailHistory.scope
            && entityNavigationStatesEqual(poppedDetail.state, nextState),
          );
          if (!restorePoppedDetail) poppedDetailRef.current = null;
        } else {
          delete nextState[ENTITY_DETAIL_HISTORY_STATE_KEY];
          detailScopeRef.current = null;
          replace = true;
        }
        destinationState = Object.keys(nextState).length > 0 ? nextState : undefined;
      }

      // Si un guard rechazó el cierre después de Back, la entrada hija exacta
      // sigue disponible hacia adelante. Restaurarla evita marcar la entrada
      // base como detalle y conserva el modelo base + una única entrada hija.
      if (restorePoppedDetail) {
        poppedDetailRef.current = null;
        detailScopeRef.current = null;
        navigate(1);
        return;
      }
      const stateChanged = !entityNavigationStatesEqual(
        location.state,
        destinationState ?? null,
      );

      if (
        destination.pathname === location.pathname &&
        destination.search === location.search &&
        (destination.hash ?? '') === location.hash &&
        !stateChanged
      ) {
        return;
      }

      navigate(destination, {
        ...options,
        replace,
        state: destinationState ?? null,
      });
    },
    [location.hash, location.pathname, location.search, location.state, navigate],
  );
}
