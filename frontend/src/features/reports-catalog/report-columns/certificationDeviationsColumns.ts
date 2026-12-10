import type { ReportColumn } from '../reportsCatalogTypes';

export const certificationDeviationsColumns = [
  { key: 'deteccion', label: 'ID de detección' },
  { key: 'detectado', label: 'Fecha de detección' },
  { key: 'evidencia_fecha', label: 'Fecha de evidencia' },
  { key: 'origen', label: 'Origen', valueDomain: 'DeviationOrigin' },
  { key: 'resultado_comparacion', label: 'Resultado de comparación', valueDomain: 'AccessComparison' },
  { key: 'desvio', label: 'Desvío' },
  { key: 'creado', label: 'Fecha creación' },
  { key: 'modificado', label: 'Fecha modificación' },
  { key: 'vencimiento', label: 'Fecha límite' },
  { key: 'tipo', label: 'Tipo', valueDomain: 'DeviationType' },
  { key: 'severidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
  { key: 'persona', label: 'Identidad', filterType: 'person' },
  { key: 'legajo', label: 'Legajo' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica', filterType: 'technical-platform' },
  { key: 'aplicacion', label: 'Aplicación', filterType: 'application' },
  { key: 'rol_permiso', label: 'Rol / permiso' },
  { key: 'descripcion', label: 'Descripción' },
  { key: 'recomendacion', label: 'Recomendación' },
  { key: 'evidencia', label: 'Evidencia', valueDomain: 'EvidenceStatus' }
] satisfies ReportColumn[];
