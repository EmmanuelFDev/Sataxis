import { describe, expect, it } from 'vitest';
import { hiddenReportTemplateCodes, reportTemplates } from './reportCatalogDefinitions';

describe('Listado exportable de Identidades', () => {
  it('declara el perfil completo de columnas, filtros y orden del catálogo', () => {
    const template = reportTemplates.find(item => item.code === 'LIST_PERSONS');

    expect(template).toBeDefined();
    expect(template!.defaultExportFormat).toBe('EXCEL');
    expect(template!.quickSearchFilter).toBe('search');
    expect(template!.statusFilter).toBe('employmentStatus');
    expect(template!.defaultSort).toEqual({ field: 'nombre', direction: 'asc' });
    expect(template!.columns.map(column => column.key)).toEqual([
      'nombre',
      'notas',
      'posicion_principal',
      'legajo',
      'email',
      'tareas_pendientes',
      'estado',
    ]);
    expect(template!.defaultColumns).toEqual(template!.columns.map(column => column.key));
    expect(template!.filters.map(filter => filter.name)).toEqual([
      'employmentStatus',
      'primaryPositionId',
    ]);
  });

  it('se conserva para exportar desde Identidades pero no se ofrece en el Centro de reportes', () => {
    expect(reportTemplates.some(item => item.code === 'LIST_PERSONS')).toBe(true);
    expect(hiddenReportTemplateCodes.has('LIST_PERSONS')).toBe(true);
  });
});
