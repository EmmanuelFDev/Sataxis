import type { ReportColumn } from '../reportsCatalogTypes';

export const sodConflictsColumns = [
  { key: 'regla', label: 'Regla' },
  { key: 'persona', label: 'Identidad', filterType: 'person' },
  { key: 'cuenta', label: 'Cuenta' },
  { key: 'plataforma_tecnica', label: 'Plataforma Técnica', filterType: 'technical-platform' },
  { key: 'severidad', label: 'Criticidad', valueDomain: 'Criticality' },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
  { key: 'detalle', label: 'Detalle' },
  { key: 'detectado', label: 'Detectado' }
] satisfies ReportColumn[];
