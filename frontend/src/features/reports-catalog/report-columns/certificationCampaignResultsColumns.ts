import type { ReportColumn } from '../reportsCatalogTypes';

export const certificationCampaignResultsColumns = [
  { key: 'inicio_ejecucion', label: 'Fecha de inicio' },
  { key: 'campaña', label: 'Campaña', required: true },
  { key: 'tipo_fila', label: 'Tipo de detalle' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica', required: true, filterType: 'technical-platform' },
  { key: 'aplicacion', label: 'Aplicación', required: true, filterType: 'application' },
  { key: 'unidad_organizativa', label: 'Unidades Organizativas', sortable: false, filterType: 'text' },
  { key: 'posiciones_laborales', label: 'Posiciones', sortable: false },
  { key: 'roles_laborales', label: 'Roles Laborales', sortable: false },
  { key: 'persona', label: 'Identidad', required: true, filterType: 'person' },
  { key: 'legajo', label: 'Legajo' },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'rol_permiso', label: 'Rol / permiso' },
  { key: 'origen_acceso', label: 'Origen' },
  { key: 'resultado', label: 'Resultado', valueDomain: 'AccessComparison' },
  { key: 'hallazgo', label: 'Desvío' },
  { key: 'severidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'decision', label: 'Decisión', valueDomain: 'CertificationDecision' },
  { key: 'accion_recomendada', label: 'Acción recomendada' },
  { key: 'evidencia', label: 'Evidencia' },
  { key: 'justificacion', label: 'Justificación' },
  { key: 'fin_ejecucion', label: 'Fin ejecución' }
] satisfies ReportColumn[];
