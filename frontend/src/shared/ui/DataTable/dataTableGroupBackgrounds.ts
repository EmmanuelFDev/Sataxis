/**
 * Clases semánticas para los fondos de separadores de grupos.
 * Los colores viven exclusivamente en DataGrid.css.
 */
export const DATA_TABLE_GROUP_BACKGROUNDS = {
  default: 'data-table-group-bg-default',
  success: 'data-table-group-bg-success',
  warning: 'data-table-group-bg-warning',
  info: 'data-table-group-bg-info',
  danger: 'data-table-group-bg-danger',
  pendingVerification: 'data-table-group-bg-pending-verification',
} as const;

export type DataTableGroupBackground = keyof typeof DATA_TABLE_GROUP_BACKGROUNDS;
