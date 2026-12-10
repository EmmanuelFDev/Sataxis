export interface TableQueryLoadingState {
  isPending: boolean;
  isPlaceholderData: boolean;
}

/**
 * Una tabla conserva sus filas durante revalidaciones silenciosas.
 * Sólo la carga inicial, el cambio de consulta con placeholder o el refresh
 * solicitado por el usuario deben activar el loader estructural.
 */
export function tableQueryLoading(
  query: TableQueryLoadingState,
  refreshing = false,
): boolean {
  return query.isPending || query.isPlaceholderData || refreshing;
}
