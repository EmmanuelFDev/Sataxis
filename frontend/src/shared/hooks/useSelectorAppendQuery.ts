import { useState, useMemo, useCallback, useEffect, useRef } from "react";
import { useQuery, useQueryClient, type QueryMeta } from "@tanstack/react-query";
import { SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';

export interface SelectorPagedResult<T> {
  items: T[];
  total: number;
  /** Coincidencias seleccionadas en todo el resultado filtrado, si el catálogo las informa. */
  selectedTotal?: number;
  page?: number;
  pageSize?: number;
  totalPages?: number;
}

export interface UseSelectorAppendQueryOptions<TItem extends { id?: string | number }, TSelectorItem,
  TPage extends SelectorPagedResult<TItem> = SelectorPagedResult<TItem>> {
  /** Clave base de React Query para almacenar individualmente las páginas */
  queryKeyPrefix: readonly unknown[];
  /** Función que realiza el fetch de una página específica */
  fetchPage: (page: number, pageSize: number, search: string, signal?: AbortSignal) => Promise<SelectorPagedResult<TItem> & TPage>;
  /** Transformador de TItem a TSelectorItem */
  mapToSelectorItem: (item: TItem) => TSelectorItem;
  /** Identidad compuesta cuando distintos tipos pueden compartir el mismo ID. */
  getItemId?: (item: TItem) => string | number;
  /** Cantidad de elementos por página */
  pageSize?: number;
  /** Término de búsqueda */
  search?: string;
  /** Habilitar o deshabilitar la query */
  enabled?: boolean;
  /** Tiempo de frescura en ms */
  staleTime?: number;
  /** Tiempo de permanencia en memoria caché en ms */
  gcTime?: number;
  meta?: QueryMeta;
  /** Actualización de listados gobernados sin cambiar la paginación del selector. */
  live?: {
    meta: QueryMeta;
    refetchInterval: (page: SelectorPagedResult<TItem> | undefined) => number | false;
  };
}

interface AppendedPages<TItem> {
  scope: string;
  firstPage: SelectorPagedResult<TItem> | undefined;
  firstPageUpdatedAt: number;
  generation: number;
  pages: TItem[][];
  currentPage: number;
  isFetching: boolean;
  reachedEnd: boolean;
  error: Error | null;
}

/**
 * Hook de paginación acumulativa (Infinite Scroll) optimizado para Modales y Selectores.
 * 
 * - La Página 1 se consulta a través de React Query estándar (useQuery), por lo que se cachea
 *   y se muestra INSTANTÁNEAMENTE (0ms, sin spinner) al volver a abrir el modal.
 * - Las páginas siguientes (2, 3, ...) se descargan bajo demanda al scrollear y se concatenan localmente.
 * - Al cerrar y reabrir el modal, el hook vuelve a mostrar limpiamente la Página 1 desde la caché,
 *   evitando por completo la saturación de red y la cascada de revalidación de páginas previas.
 */
export function useSelectorAppendQuery<TItem extends { id?: string | number }, TSelectorItem,
  TPage extends SelectorPagedResult<TItem> = SelectorPagedResult<TItem>>({
  queryKeyPrefix,
  fetchPage,
  mapToSelectorItem,
  getItemId,
  pageSize = 10,
  search = "",
  enabled = true,
  staleTime = 60_000,
  gcTime = 300_000,
  meta,
  live,
}: UseSelectorAppendQueryOptions<TItem, TSelectorItem, TPage>) {
  let queryClient: ReturnType<typeof useQueryClient> | undefined;
  try {
    queryClient = useQueryClient();
  } catch {
    queryClient = undefined;
  }
  const queryScope = JSON.stringify([queryKeyPrefix, pageSize, search, enabled]);

  // Consulta de la Página 1 mediante React Query estándar
  const page1Query = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    queryKey: [...queryKeyPrefix, "page", 1, pageSize, search],
    queryFn: ({ signal }) => fetchPage(1, pageSize, search, signal),
    enabled: Boolean(queryClient) && enabled,
    staleTime,
    gcTime,
    meta: { ...meta, ...live?.meta },
    refetchInterval: live ? current => live.refetchInterval(current.state.data) : undefined,
    refetchIntervalInBackground: false,
  }, queryClient);

  const [pagination, setPagination] = useState<AppendedPages<TItem>>(() => ({
    scope: queryScope, firstPage: page1Query.data, firstPageUpdatedAt: page1Query.dataUpdatedAt, generation: 0,
    pages: [], currentPage: 1, isFetching: false, reachedEnd: false, error: null,
  }));
  let currentPagination = pagination;
  if (pagination.scope !== queryScope || pagination.firstPage !== page1Query.data
    || pagination.firstPageUpdatedAt !== page1Query.dataUpdatedAt) {
    // No publicar ni siquiera un render con páginas de otro filtro o de otra lectura.
    currentPagination = {
      scope: queryScope, firstPage: page1Query.data, firstPageUpdatedAt: page1Query.dataUpdatedAt,
      generation: pagination.generation + 1,
      pages: [], currentPage: 1, isFetching: false, reachedEnd: false, error: null,
    };
    setPagination(currentPagination);
  }
  const paginationRef = useRef(currentPagination);
  paginationRef.current = currentPagination;
  const requestRef = useRef<{ generation: number; controller: AbortController } | null>(null);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => { mounted.current = false; requestRef.current?.controller.abort(); requestRef.current = null; };
  }, []);
  const generation = currentPagination.generation;
  useEffect(() => () => {
    if (requestRef.current?.generation === generation) {
      requestRef.current.controller.abort();
      requestRef.current = null;
    }
  }, [generation]);
  const previousScope = useRef(queryScope);
  useEffect(() => {
    const changed = previousScope.current !== queryScope;
    previousScope.current = queryScope;
    if (changed && enabled) {
      // Compartir la lectura que el cambio de ámbito ya pudo iniciar.
      void page1Query.refetch({ cancelRefetch: false });
    }
  }, [enabled, queryScope, page1Query.refetch]);
  const appendedPages = currentPagination.pages;

  const total = page1Query.data?.total ?? 0;
  const selectedTotal = page1Query.data?.selectedTotal;
  const page1ItemsCount = page1Query.data?.items?.length ?? 0;
  const isPage1Partial = page1Query.isSuccess && page1ItemsCount < pageSize;

  // Unificamos la Página 1 de la caché con las páginas acumuladas
  const rawItems = useMemo(() => {
    const page1Items = page1Query.data?.items ?? [];
    if (appendedPages.length === 0) return page1Items;

    const all = [...page1Items, ...appendedPages.flat()];
    const seen = new Set<string | number>();
    return all.filter((item) => {
      const id = getItemId ? getItemId(item) : item.id;
      if (id === undefined || id === null) return true;
      if (seen.has(id)) return false;
      seen.add(id);
      return true;
    });
  }, [page1Query.data?.items, appendedPages, getItemId]);

  const items = useMemo(() => {
    return rawItems.map(mapToSelectorItem);
  }, [rawItems, mapToSelectorItem]);

  const hasNextPage = !currentPagination.reachedEnd && !isPage1Partial && rawItems.length < total;

  const fetchNextPage = useCallback(async () => {
    const current = paginationRef.current;
    if (!queryClient || !enabled || page1Query.isFetching || !hasNextPage
      || current.reachedEnd || requestRef.current?.generation === current.generation) return;
    requestRef.current?.controller.abort();
    const request = { generation: current.generation, controller: new AbortController() };
    requestRef.current = request;
    const isCurrentRequest = () => mounted.current && requestRef.current === request
      && paginationRef.current.generation === request.generation;
    const updatePagination = (update: (previous: AppendedPages<TItem>) => AppendedPages<TItem>) => {
      if (!isCurrentRequest()) return;
      const next = update(paginationRef.current);
      paginationRef.current = next;
      setPagination(next);
    };
    const nextPage = current.currentPage + 1;
    updatePagination(previous => ({ ...previous, isFetching: true, error: null }));
    try {
      const result = await queryClient.fetchQuery<SelectorPagedResult<TItem>>({
        queryKey: [...queryKeyPrefix, "page", nextPage, pageSize, search,
          'first-page', current.firstPageUpdatedAt, 'generation', current.generation],
        queryFn: ({ signal }) => fetchPage(nextPage, pageSize, search, AbortSignal.any([signal, request.controller.signal])),
        // Una página de una lectura anterior no se reutiliza como continuación nueva.
        staleTime: 0,
        gcTime,
      });
      if (!isCurrentRequest() || request.controller.signal.aborted) return;
      updatePagination(previous => ({
        ...previous,
        pages: result.items.length ? [...previous.pages, result.items] : previous.pages,
        currentPage: nextPage,
        reachedEnd: result.items.length < pageSize,
      }));
    } catch (err) {
      if (!isCurrentRequest()) return;
      updatePagination(previous => ({ ...previous,
        error: err instanceof Error ? err : new Error('No se pudo cargar la siguiente página de opciones.'),
      }));
    } finally {
      if (isCurrentRequest()) {
        updatePagination(previous => ({ ...previous, isFetching: false }));
        requestRef.current = null;
      }
    }
  }, [
    enabled,
    page1Query.isFetching,
    hasNextPage,
    queryClient,
    queryKeyPrefix,
    pageSize,
    search,
    fetchPage,
    gcTime,
  ]);

  const refetch = useCallback(async () => {
    if (!enabled) return page1Query;
    const current = paginationRef.current;
    const reset = { ...current, generation: current.generation + 1,
      pages: [], currentPage: 1, isFetching: false, reachedEnd: false, error: null };
    paginationRef.current = reset;
    requestRef.current?.controller.abort();
    requestRef.current = null;
    setPagination(reset);
    return page1Query.refetch({ cancelRefetch: false });
  }, [enabled, page1Query]);

  return {
    data: rawItems,
    items,
    total,
    selectedTotal,
    isLoading: page1Query.isLoading && !page1Query.data,
    isError: page1Query.isError || currentPagination.error !== null,
    error: page1Query.error ?? currentPagination.error,
    isFetchingNextPage: currentPagination.isFetching,
    hasNextPage,
    fetchNextPage,
    refetch,
    rawQuery: page1Query,
  };
}
