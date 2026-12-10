import type { ReportColumn } from '../reportsCatalogTypes';

export const loadEventsColumns = [
  { key: 'fecha', label: 'Fecha y hora' },
  { key: 'usuario', label: 'Usuario' },
  { key: 'accion', label: 'Carga', valueDomain: 'AuditAction' },
  { key: 'mensaje', label: 'Detalle', sortable: false },
  { key: 'resultado', label: 'Resultado', valueDomain: 'Result' },
  { key: 'codigo', label: 'Código' },
  { key: 'correlacion_tecnica', label: 'Correlación técnica' }
] satisfies ReportColumn[];
