import type { ReportColumn } from '../reportsCatalogTypes';

export const sysUserListColumns = [
  { key: 'nombre', label: 'Usuario', required: true },
  { key: 'usuario', label: 'Nombre de usuario' },
  { key: 'email', label: 'Correo' },
  { key: 'roles_asignados', label: 'Roles asignados', sortable: false },
  { key: 'tipo', label: 'Tipo' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const sysGroupListColumns = [
  { key: 'nombre', label: 'Grupo de acceso', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'origen', label: 'Origen' },
  { key: 'creado', label: 'Creación' },
  { key: 'modificado', label: 'Modificación' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];

export const sysRoleListColumns = [
  { key: 'nombre', label: 'Rol de acceso', required: true },
  { key: 'codigo', label: 'Código' },
  { key: 'tipo', label: 'Tipo', sortable: false },
  { key: 'asignaciones', label: 'Asignaciones', sortable: false },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
] satisfies ReportColumn[];
