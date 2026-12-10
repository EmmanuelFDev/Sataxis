import type { ReportColumn } from '../reportsCatalogTypes';

export const technicalPlatformListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'responsable_tecnico', label: 'Responsable técnico' },
  { key: 'responsable_funcional', label: 'Responsable funcional' },
  { key: 'responsable_seguridad', label: 'Responsable de seguridad' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

const technicalAccessCatalogListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica' },
  { key: 'aplicacion', label: 'Aplicación' },
  { key: 'conector', label: 'Conector' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const technicalRoleListColumns = technicalAccessCatalogListColumns;
export const technicalPermissionListColumns = technicalAccessCatalogListColumns;

export const accountListColumns = [
  { key: 'cuenta', label: 'Nombre', required: true },
  { key: 'legajo', label: 'Legajo' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'dominio', label: 'Dominio' },
  { key: 'persona', label: 'Persona' },
  { key: 'clasificacion', label: 'Clasificación' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const technicalConnectionListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica' },
  { key: 'cantidad_conectores', label: 'Cant. Conectores' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const connectorListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica' },
  { key: 'conexion', label: 'Conexión' },
  { key: 'ambiente', label: 'Ambiente' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];
