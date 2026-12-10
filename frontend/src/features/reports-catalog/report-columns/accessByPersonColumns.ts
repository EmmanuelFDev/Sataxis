import type { ReportColumn } from '../reportsCatalogTypes';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';

export const accessByPersonColumns = [
  { key: 'persona', label: 'Identidad', filterType: 'person' },
  { key: 'legajo', label: 'Legajo' },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica', filterType: 'technical-platform' },
  { key: 'aplicacion', label: 'Aplicación', sortable: false, filterType: 'application' },
  { key: 'roles_esperados', label: 'Roles esperados', sortable: false },
  { key: 'permisos_esperados', label: 'Permisos esperados', sortable: false },
  { key: 'roles_observados', label: 'Roles observados', sortable: false },
  { key: 'permisos_observados', label: 'Permisos observados', sortable: false },
  { key: 'comparacion_accesos', label: 'Comparación', sortable: false, valueDomain: 'AccessComparison' },
  { key: 'esperado_calculado_al', label: 'Esperado calculado al' },
  { key: 'evidencia_desde', label: 'Evidencia más antigua' },
  { key: 'evidencia_fecha', label: 'Fecha de evidencia' },
  { key: 'estado_evidencia', label: 'Estado de evidencia', valueDomain: 'EvidenceStatus' },
  { key: 'evidencia', label: 'Evidencia', sortable: false },
  { key: 'privilegiada', label: 'Privilegiada', valueDomain: 'Privilege' },
  { key: 'tecnica', label: 'Técnica', valueDomain: 'Boolean' },
  ...(SHOW_ORPHAN_REFERENCES ? [{ key: 'huerfana', label: 'Huérfana', valueDomain: 'Boolean' as const }] : []),
  { key: 'ultimo_login', label: 'Último acceso' },
  { key: 'vence', label: 'Vencimiento de Cuenta' }
] satisfies ReportColumn[];
