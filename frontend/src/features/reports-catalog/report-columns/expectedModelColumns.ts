import type { ReportColumn } from '../reportsCatalogTypes';

export const expectedModelColumns = [
  { key: 'puesto', label: 'Rol / posición laboral', required: true, filterType: 'position' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica', filterType: 'technical-platform' },
  { key: 'aplicacion', label: 'Aplicación', filterType: 'application' },
  { key: 'tipo', label: 'Tipo de acceso', valueDomain: 'MaterializationMode' },
  { key: 'acceso_esperado', label: 'Acceso esperado' },
  { key: 'mecanismo_asignacion', label: 'Cómo se asigna' },
  { key: 'objeto_tecnico', label: 'Objeto técnico' },
  { key: 'conector', label: 'Conector de aplicación' },
  { key: 'comando_consulta', label: 'Consulta del estado real', sortable: false },
  { key: 'comando_alta', label: 'Comando / acción de alta', sortable: false },
  { key: 'comando_baja', label: 'Comando / acción de baja', sortable: false },
  { key: 'comando_validacion', label: 'Verificación posterior', sortable: false },
  { key: 'comando_reversion', label: 'Reversión configurada', sortable: false },
  { key: 'modo_aplicacion', label: 'Modo de aplicación', valueDomain: 'ApplicationMode' },
  { key: 'requerido', label: 'Requerido', valueDomain: 'Boolean' },
  { key: 'criticidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' }
] satisfies ReportColumn[];
