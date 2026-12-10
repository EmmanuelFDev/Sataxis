/**
 * Configuración visual única para la carga de tablas de SATAxis.
 * Cambiar este booleano alterna globalmente entre skeleton y spinner.
 */
export const TABLES_USE_SKELETON_LOADING = true;

export const DEFAULT_TABLE_LOADING_VARIANT = TABLES_USE_SKELETON_LOADING
  ? 'skeleton'
  : 'spinner';
