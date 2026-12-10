import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { useCallback, useRef, useState } from 'react';

export interface UseTableQueryRefreshOptions {
  /** Claves de las consultas que componen el listado visible. */
  queryKeys: readonly QueryKey[];
  /** Ajustes de UI que deben ocurrir antes de recargar, por ejemplo volver a página 1. */
  onBeforeRefresh?: () => void;
}

/**
 * Estado exclusivo del refresco solicitado por el usuario.
 *
 * Regla para tablas:
 * - El botón Actualizar usa este hook: recarga cada consulta activa una sola vez y muestra loader.
 * - Las mutaciones NO deben usar `refresh`; invalidan/parchean la caché en silencio.
 */
export function useTableQueryRefresh({
  queryKeys,
  onBeforeRefresh,
}: UseTableQueryRefreshOptions) {
  const queryClient = useQueryClient();
  const [refreshing, setRefreshing] = useState(false);
  const queryKeysRef = useRef(queryKeys);
  const onBeforeRefreshRef = useRef(onBeforeRefresh);
  queryKeysRef.current = queryKeys;
  onBeforeRefreshRef.current = onBeforeRefresh;

  const refresh = useCallback(async () => {
    setRefreshing(true);
    onBeforeRefreshRef.current?.();
    try {
      await Promise.all(
        queryKeysRef.current.map((queryKey) =>
          queryClient.refetchQueries({ queryKey, exact: false, type: 'active' }),
        ),
      );
    } finally {
      setRefreshing(false);
    }
  }, [queryClient]);

  return { refresh, refreshing };
}
