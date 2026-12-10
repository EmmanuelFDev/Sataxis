import type { ReportColumn } from '../reportsCatalogTypes';

export const auditLoginColumns = [
  { key: 'fecha', label: 'Fecha y hora', required: true },
  { key: 'usuario', label: 'Usuario', required: true },
  { key: 'accion', label: 'Acción', valueDomain: 'AuditAction' },
  { key: 'resultado', label: 'Resultado', valueDomain: 'AuditResult' },
  { key: 'ip', label: 'IP' },
  { key: 'codigo', label: 'Código' },
  { key: 'correlacion_tecnica', label: 'Correlación técnica' }
] satisfies ReportColumn[];
