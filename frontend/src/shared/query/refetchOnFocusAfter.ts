interface FocusRefreshQueryState {
  state: {
    dataUpdatedAt: number;
    isInvalidated: boolean;
    status: 'pending' | 'error' | 'success';
  };
}

/** Revalidar al volver sólo si falta el snapshot o ya venció la última lectura.
 * Una invalidación explícita y un error no esperan el intervalo de foco. */
export function refetchOnFocusAfter(query: FocusRefreshQueryState, intervalMs: number): boolean {
  const { dataUpdatedAt, isInvalidated, status } = query.state;
  return dataUpdatedAt === 0 || isInvalidated || status === 'error'
    || Date.now() - dataUpdatedAt >= intervalMs;
}
