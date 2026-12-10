import type { QueryClient, QueryKey } from '@tanstack/react-query';

export interface WaitForQueryProjectionOptions<TData> {
  queryClient: QueryClient;
  queryKey: QueryKey;
  predicate: (data: TData | undefined) => boolean;
  timeoutMs?: number;
}

/**
 * Mantiene pendiente el feedback de una orden hasta que la lectura autoritativa
 * refleje el cambio. No crea polling: observa las actualizaciones que producen
 * la invalidación inicial y SignalR.
 */
export function waitForQueryProjection<TData>({
  queryClient,
  queryKey,
  predicate,
  timeoutMs = 12_000,
}: WaitForQueryProjectionOptions<TData>): Promise<boolean> {
  if (predicate(queryClient.getQueryData<TData>(queryKey))) {
    return Promise.resolve(true);
  }

  return new Promise((resolve) => {
    let settled = false;
    const finish = (projected: boolean) => {
      if (settled) return;
      settled = true;
      clearTimeout(timeout);
      unsubscribe();
      resolve(projected);
    };
    const query = queryClient.getQueryCache().find({ queryKey, exact: true });
    const queryHash = query?.queryHash;
    const unsubscribe = queryClient.getQueryCache().subscribe((event) => {
      if (queryHash && event.query.queryHash !== queryHash) return;
      if (predicate(queryClient.getQueryData<TData>(queryKey))) finish(true);
    });
    const timeout = setTimeout(() => finish(false), timeoutMs);
  });
}
