import type { ReportColumn } from '../reportsCatalogTypes';

const basicFormalCatalogListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const organizationUnitListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'responsable', label: 'Responsable' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const organizationUnitTypeListColumns = basicFormalCatalogListColumns;
export const businessProcessListColumns = basicFormalCatalogListColumns;
export const costCenterListColumns = basicFormalCatalogListColumns;

export const positionListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'responsable', label: 'Responsable' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const laborRoleListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'modificado', label: 'Última modificación' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];
