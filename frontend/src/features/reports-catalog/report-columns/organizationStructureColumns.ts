import type { ReportColumn } from '../reportsCatalogTypes';

export const organizationStructureColumns = [
  { key: 'tipo', label: 'Tipo', filterType: 'organization-unit-type' },
  { key: 'codigo', label: 'Código interno' },
  { key: 'nombre', label: 'Nombre' },
  { key: 'padre', label: 'Depende de' },
  { key: 'estado', label: 'Estado', valueDomain: 'Status' },
  { key: 'modificado', label: 'Fecha modificación' }
] satisfies ReportColumn[];
