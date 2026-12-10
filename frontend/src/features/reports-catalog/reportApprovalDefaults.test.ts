import { describe, expect, it } from 'vitest';
import { reportTemplates } from './reportCatalogDefinitions';
import { appliedFiltersForReport, buildReportFilterDefinitions, defaultColumnsFor, filtersForTemplate, reportPresentationColumns } from './reportCatalogModel';

describe('Estado inicial de Solicitudes de aprobación', () => {
  const template = reportTemplates.find(item => item.code === 'APPROVAL_HISTORY')!;

  it('abre sin filtros preaplicados y conserva la presentación inicial del backend', () => {
    const filters = filtersForTemplate(template, {}, '2026-11-03T10:00:00-03:00');

    for (const filter of template.filters)
      expect(filters[filter.name]).toBe('');
    expect(appliedFiltersForReport(template, filters)).toEqual([]);
    expect(filters.sortBy).toBe('fecha_solicitud');
    expect(filters.sortDir).toBe('desc');
    expect(reportPresentationColumns(template, filters)).toEqual(defaultColumnsFor(template));
    expect(defaultColumnsFor(template)).toEqual([
      'solicitud', 'accion', 'fecha_solicitud', 'solicitante', 'recurso',
      'nivel', 'decisor', 'fecha_decision', 'decision', 'resultado_solicitud',
    ]);
    expect(defaultColumnsFor(template)).not.toContain('codigo_recurso');
    expect(defaultColumnsFor(template)).not.toContain('codigo_politica');
    expect(template.columns).toHaveLength(36);
    expect(template.columns.map(column => column.key)).toEqual(expect.arrayContaining([
      'decisiones_requeridas', 'decisiones_aprobadas', 'causa_bloqueo',
    ]));
    expect(template.columns.find(column => column.key === 'solicitud')).toMatchObject({ label: 'ID de solicitud', required: true });
    expect(template.columns.find(column => column.key === 'accion')).toMatchObject({ label: 'Acción solicitada', required: true });
    expect(template.columns.find(column => column.key === 'justificacion')?.label).toBe('Motivo solicitud');
    expect(template.columns.find(column => column.key === 'contexto_afectado')).toMatchObject({ sortable: false, filterable: false });
    expect(template.columns.find(column => column.key === 'codigo_recurso')?.label).toBe('Código del Recurso');
    expect(template.columns.find(column => column.key === 'codigo_politica')?.label).toBe('Código de Política');
    expect(buildReportFilterDefinitions(template).some(filter => filter.name === 'column_contexto_afectado')).toBe(false);
  });

  it('mantiene la vista por decisiones aunque una navegación antigua incluya el detalle de solicitudes', () => {
    const filters = filtersForTemplate(template, { detalle: 'solicitudes' }, '2026-11-03T10:00:00-03:00');

    expect(filters.detalle).toBeUndefined();
    expect(reportPresentationColumns(template, filters)).toEqual(defaultColumnsFor(template));
  });

  it('usa dominios cerrados y selectores remotos según el contrato real', () => {
    const definitions = buildReportFilterDefinitions(template);
    expect(template.quickSearchFilter).toBe('solicitud');
    expect(template.quickSearchPlaceholder).toBe('Buscar por ID de solicitud...');
    expect(template.statusFilter).toBe('resultado_solicitud');
    expect(template.showStatusFilterInFilterMenu).toBe(false);
    expect(template.filters.find(filter => filter.name === 'accion')).toMatchObject({
      type: 'select',
      optionsSource: 'backend',
    });
    expect(definitions.map(filter => [filter.name, filter.type])).toEqual([
      ['dateFrom', 'date'], ['dateTo', 'date'], ['criterio_fecha', 'select'],
      ['resultado_solicitud', 'select'], ['decision', 'select'], ['requester_public_id', 'sys-user'],
      ['decider_public_id', 'sys-user'], ['accion', 'select'], ['recurso', 'text'], ['tipo_recurso', 'select'],
      ['politica', 'text'], ['solicitud', 'text'], ['person_public_id', 'person'], ['account_public_id', 'account'],
      ['application_public_id', 'application'], ['technical_platform_public_id', 'technical-platform'],
      ['connector_public_id', 'connector'],
    ]);
    expect(definitions.filter(filter => filter.group === 'additional').map(filter => filter.name)).toEqual([
      'requester_public_id', 'decider_public_id', 'accion', 'recurso', 'tipo_recurso', 'politica', 'solicitud',
      'person_public_id', 'account_public_id', 'application_public_id', 'technical_platform_public_id',
      'connector_public_id',
    ]);
    expect(definitions.some(filter => filter.name === 'detalle')).toBe(false);
    const resourceTypes = definitions.find(filter => filter.name === 'tipo_recurso')?.options ?? [];
    expect(resourceTypes).toContainEqual({ value: 'CostCenter', label: 'Centro de costo' });
    expect(resourceTypes).toContainEqual({ value: 'AccessRemediationTask', label: 'Tarea de remediación de acceso' });
  });

  it.each(['', 'decisiones', 'solicitudes'])('respeta las columnas elegidas en el detalle %s', detalle => {
    const selected = ['solicitud', 'solicitante', 'designado', 'decisor', 'fecha_decision', 'codigo_recurso', 'codigo_politica'];
    const original = [...selected];
    expect(reportPresentationColumns(template, { detalle }, selected)).toEqual(selected);
    expect(selected).toEqual(original);
    expect(reportPresentationColumns(template, { detalle }, ['solicitud'])).toEqual(['solicitud']);
  });

  it('conserva la presentación por defecto de solicitudes cuando no hay selección', () => {
    expect(reportPresentationColumns(template, { detalle: 'solicitudes' })).toEqual([
      'solicitud', 'accion', 'fecha_solicitud', 'solicitante', 'recurso', 'resultado_solicitud',
      'fecha_resolucion', 'politica', 'contexto_afectado', 'justificacion', 'observaciones',
    ]);
  });
});

describe('Filtros de evidencia de plataforma', () => {
  const template = reportTemplates.find(item => item.code === 'PLATFORM_CHANGE_EVIDENCE')!;

  it('expone sólo filtros respaldados por valores crudos del backend', () => {
    expect(buildReportFilterDefinitions(template).map(filter => [filter.name, filter.type])).toEqual([
      ['dateFrom', 'date'], ['dateTo', 'date'], ['provider', 'select'], ['account_public_id', 'account'],
      ['person_public_id', 'person'], ['operation', 'select'], ['evidence_status', 'select'],
      ['verification_status', 'select'],
    ]);
    expect(template.filters.some(filter => filter.name === 'technical_platform_public_id')).toBe(false);
    expect(template.filters.find(filter => filter.name === 'verification_status')?.options?.map(option => option.value)).toEqual([
      '', 'Executed', 'VerificationFailed', 'Failed', 'DryRunCompleted',
    ]);
  });
});
