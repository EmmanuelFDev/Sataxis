import type { ReportColumn } from '../reportsCatalogTypes';

export const organizationPersonnelColumns = [
  { key: 'legajo', label: 'Legajo', required: true },
  { key: 'persona', label: 'Identidad', required: true },
  { key: 'email', label: 'Email' },
  { key: 'empresa', label: 'Empresa' },
  { key: 'sucursal', label: 'Sucursal' },
  { key: 'unidad_organizativa', label: 'Unidad organizativa' },
  { key: 'tipo_unidad_organizativa', label: 'Tipo de unidad', filterType: 'organization-unit-type' },
  { key: 'centro_costo', label: 'Centro de costo' },
  { key: 'posicion_principal', label: 'Posición principal' },
  { key: 'responsable_posicion_principal', label: 'Responsable de la Posición principal', sortable: true },
  { key: 'responsables_posiciones_laborales', label: 'Responsables de Posiciones laborales', sortable: false },
  { key: 'posiciones_laborales', label: 'Posiciones laborales', sortable: false },
  { key: 'roles_laborales', label: 'Roles laborales', sortable: false },
  { key: 'cuentas', label: 'Cuentas asociadas' },
  { key: 'estado_laboral', label: 'Estado laboral', valueDomain: 'EmploymentStatus' },
  { key: 'alta', label: 'Fecha de ingreso' },
  { key: 'baja', label: 'Fecha de baja' },
  { key: 'relaciones_completas', label: 'Relaciones completas' }
] satisfies ReportColumn[];
