import type { ReportColumn } from '../reportsCatalogTypes';

const agileSimpleStructureListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'responsable', label: 'Responsable' },
  { key: 'identidades_vigentes', label: 'Identidades vigentes' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const agileTribeListColumns = agileSimpleStructureListColumns;
export const agileChapterListColumns = agileSimpleStructureListColumns;
export const agileGuildListColumns = agileSimpleStructureListColumns;

export const agileSquadListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tribe', label: 'Tribe', sortable: false },
  { key: 'dueno_producto', label: 'Dueño del Producto' },
  { key: 'lider_tecnico', label: 'Líder técnico' },
  { key: 'responsable_funcional', label: 'Responsable funcional' },
  { key: 'identidades_vigentes', label: 'Identidades vigentes' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const agileRoleListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'configuraciones', label: 'Configuraciones' },
  { key: 'identidades_vigentes', label: 'Identidades vigentes' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const agileRoleConfigurationListColumns = [
  { key: 'rol_agile', label: 'Rol Agile', required: true },
  { key: 'codigo_rol_agile', label: 'Código de Rol Agile' },
  { key: 'tipo_estructura', label: 'Tipo de estructura' },
  { key: 'estructura', label: 'Estructura' },
  { key: 'acceso_tecnico', label: 'Acceso técnico', sortable: false },
  { key: 'identidades_vigentes', label: 'Identidades vigentes' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const agileOverviewListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];
