import type { ReportColumn } from '../reportsCatalogTypes';

export const applicationListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'procesos_negocio', label: 'Procesos de negocio', sortable: false },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];
