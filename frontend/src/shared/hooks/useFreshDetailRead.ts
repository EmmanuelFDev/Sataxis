import { useRef } from 'react';
import type { UseQueryResult } from '@tanstack/react-query';

/** Presenta el detalle sólo después de una lectura de esta apertura. */
export function useFreshDetailRead<T>(id: string | null | undefined, query: UseQueryResult<T, Error>) {
  const read = useRef({ id, ready: false });
  if (read.current.id !== id) read.current = { id, ready: false };
  if (id && query.isFetchedAfterMount && query.isSuccess && !query.isRefetchError && !query.isFetching) {
    read.current.ready = true;
  }

  return {
    data: read.current.ready ? query.data : undefined,
    isLoading: Boolean(id) && !read.current.ready && (query.isLoading || query.isFetching),
    isError: Boolean(id) && !read.current.ready && (query.isError || query.isRefetchError),
  };
}
