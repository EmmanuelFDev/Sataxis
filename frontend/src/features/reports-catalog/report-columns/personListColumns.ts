import type { ReportColumn } from '../reportsCatalogTypes';

export const personListColumns = [
  { key: 'nombre', label: 'Nombre', required: true },
  { key: 'notas', label: 'Notas', sortable: false },
  { key: 'posicion_principal', label: 'Posición laboral principal' },
  { key: 'legajo', label: 'Legajo' },
  { key: 'email', label: 'Correo electrónico' },
  { key: 'tareas_pendientes', label: 'Tareas pendientes', sortable: false },
  { key: 'estado', label: 'Estado', valueDomain: 'EmploymentStatus' },
] satisfies ReportColumn[];
