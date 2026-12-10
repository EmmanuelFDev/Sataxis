// @vitest-environment jsdom

import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it } from 'vitest';
import { reportTemplates } from '../../reportCatalogDefinitions';
import { buildReportFilterDefinitions, filtersForTemplate } from '../../reportCatalogModel';
import {
  AuditChangeMultilineCell,
  formatNaturalAuditFieldsSummary,
} from '@/shared/ui/AuditChangeMultilineCell/AuditChangeMultilineCell';
import { renderReportCell } from './reportCellPresenters';
import { resolveReportTableColumns } from './resolveReportTableColumns';
import type { ReportTableRow } from './reportTableTypes';

afterEach(cleanup);

describe('Auditoría de actividad (AUD_ACTIVITY) — cambios multilínea, columnas y filtros', () => {
  it('abre ordenada por fecha descendente para mostrar primero la actividad más reciente', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    const filters = filtersForTemplate(template, {}, '2026-11-25T14:00:00-03:00');

    expect(template.defaultSort).toEqual({ field: 'fecha', direction: 'desc' });
    expect(filters.sortBy).toBe('fecha');
    expect(filters.sortDir).toBe('desc');
  });

  it('genera el resumen natural exacto para 1, 2, 3 y más de 3 campos', () => {
    expect(formatNaturalAuditFieldsSummary([])).toBe('—');
    expect(formatNaturalAuditFieldsSummary(['Nombre'])).toBe('Nombre');
    expect(formatNaturalAuditFieldsSummary(['Nombre', 'Estado'])).toBe('Nombre y Estado');
    expect(formatNaturalAuditFieldsSummary(['Nombre', 'Detalle', 'Estado'])).toBe('Nombre, Detalle y Estado');
    expect(formatNaturalAuditFieldsSummary(['Nombre', 'Detalle', 'Estado', 'Código', 'Notas']))
      .toBe('Nombre, Detalle, Estado y 2 más');
  });

  it('muestra hasta 3 líneas visibles, resumen +N campos/+N cambios y abre el popover canónico de listado con título y scroll en campos, antes y después', async () => {
    const user = userEvent.setup();
    const fieldsValue = ['Código', 'Descripción', 'Detalle', 'Estado', 'Nombre'].join('\n');
    const beforeValue = [
      'Código: P1',
      'Descripción: Anterior',
      'Detalle: Texto anterior',
      'Estado: Activo',
      'Nombre: Responsable',
    ].join('\n');
    const afterValue = [
      'Código: P2',
      'Descripción: Nueva',
      'Detalle: Texto nuevo',
      'Estado: Inactivo',
      'Nombre: Responsable principal',
    ].join('\n');

    render(
      <div>
        <AuditChangeMultilineCell value={fieldsValue} mode="fields" columnLabel="Campos modificados" />
        <AuditChangeMultilineCell value={beforeValue} mode="values" columnLabel="Antes" />
        <AuditChangeMultilineCell value={afterValue} mode="values" columnLabel="Después" />
      </div>,
    );

    expect(screen.queryByText('5 campos')).toBeNull();
    expect(screen.getByText('Código')).toBeTruthy();
    expect(screen.getByText('Descripción')).toBeTruthy();
    expect(screen.getByText('Detalle')).toBeTruthy();
    expect(screen.getByText('+2 campos')).toBeTruthy();
    expect(screen.queryByText('Nombre')).toBeNull();

    const beforeCell = screen.getByRole('button', { name: /^Antes:/ });
    expect(beforeCell.textContent).toContain('Código: P1');
    expect(beforeCell.textContent).toContain('Descripción: Anterior');
    expect(beforeCell.textContent).toContain('Detalle: Texto anterior');
    expect(screen.getAllByText('+2 cambios')).toHaveLength(2);

    // Al hacer hover sobre Campos modificados abre el popover con título y los 5 campos completos
    const fieldsTrigger = screen.getByRole('button', {
      name: 'Código, Descripción, Detalle y 2 más: Código, Descripción, Detalle, Estado, Nombre',
    });
    await user.hover(fieldsTrigger);
    expect(await screen.findByText('Campos modificados')).toBeTruthy();
    expect(screen.queryByText('Campos modificados (5)')).toBeNull();
    expect(await screen.findByText('Estado')).toBeTruthy();
    expect(await screen.findByText('Nombre')).toBeTruthy();
    await user.unhover(fieldsTrigger);

    // Al hacer hover sobre Antes abre el popover sin contador y los 5 pares campo: valor
    await user.hover(beforeCell);
    expect(await screen.findByText('Antes')).toBeTruthy();
    expect(screen.queryByText('Antes (5)')).toBeNull();
    expect(await screen.findByText('Responsable')).toBeTruthy();
    await user.unhover(beforeCell);

    // Al hacer hover sobre Después abre el popover sin contador y los 5 pares campo: valor
    const afterTrigger = screen.getByRole('button', { name: /^Después:/ });
    await user.hover(afterTrigger);
    expect(await screen.findByText('Después')).toBeTruthy();
    expect(screen.queryByText('Después (5)')).toBeNull();
    expect(await screen.findByText('Responsable principal')).toBeTruthy();
  });

  it('muestra 1, 2 y 3 campos sin desbordar ni agregar +N y deja vacío cuando no hay cambios reales', () => {
    const { rerender } = render(<AuditChangeMultilineCell value="—" mode="fields" emptyValue="" />);
    expect(screen.queryByText('—')).toBeNull();
    expect(screen.queryByText(/campo/)).toBeNull();

    rerender(<AuditChangeMultilineCell value="Nombre" mode="fields" />);
    expect(screen.getByText('Nombre')).toBeTruthy();
    expect(screen.queryByText(/campos/)).toBeNull();

    rerender(<AuditChangeMultilineCell value={'Estado\nNombre'} mode="fields" />);
    expect(screen.queryByText('2 campos')).toBeNull();
    expect(screen.getByText('Estado')).toBeTruthy();
    expect(screen.getByText('Nombre')).toBeTruthy();
    expect(screen.queryByText(/\+/)).toBeNull();

    rerender(<AuditChangeMultilineCell value={'Detalle\nEstado\nNombre'} mode="fields" />);
    expect(screen.queryByText('3 campos')).toBeNull();
    expect(screen.getByText('Detalle')).toBeTruthy();
    expect(screen.getByText('Estado')).toBeTruthy();
    expect(screen.getByText('Nombre')).toBeTruthy();
    expect(screen.queryByText(/\+/)).toBeNull();
  });

  it('conserva todas las columnas, prioriza la jerarquía operativa y expone los filtros principales', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    expect(template.defaultColumns).toEqual([
      'fecha',
      'accion',
      'usuario',
      'solicitado_por',
      'entidad',
      'registro',
      'motivo',
      'resultado',
    ]);
    expect(template.defaultColumns).not.toContain('antes');
    expect(template.defaultColumns).not.toContain('despues');
    expect(template.defaultColumns).not.toContain('cambio');
    expect(template.columns.map(column => column.key)).toEqual(expect.arrayContaining([
      'fecha', 'accion', 'usuario', 'solicitado_por', 'categoria', 'entidad', 'registro',
      'campos_modificados', 'antes', 'despues', 'motivo', 'resultado', 'cambio', 'modulo',
      'severidad', 'mensaje', 'detalle_error', 'error_code', 'metodo', 'ruta', 'fuente',
      'tipo_evento', 'codigo', 'autor_motivo', 'tarea_origen', 'correlacion_tecnica',
    ]));

    const summaryColumn = template.columns.find(column => column.key === 'cambio');
    expect(summaryColumn?.label).toBe('Resumen del cambio');

    const resolvedAll = resolveReportTableColumns(
      'AUD_ACTIVITY',
      template.columns,
      template.columns,
    );
    expect(resolvedAll.find(c => c.key === 'campos_modificados')?.presenter).toBe('auditChangeFields');
    expect(resolvedAll.find(c => c.key === 'antes')?.presenter).toBe('auditChangeValues');
    expect(resolvedAll.find(c => c.key === 'despues')?.presenter).toBe('auditChangeValues');
    expect(resolvedAll.find(c => c.key === 'accion')?.presenter).toBe('auditAction');
    expect(resolvedAll.find(c => c.key === 'categoria')?.emphasizePrimary).toBe(false);
    expect(resolvedAll.find(c => c.key === 'entidad')?.emphasizePrimary).toBe(false);
    expect(resolvedAll.find(c => c.key === 'registro')?.emphasizePrimary).toBe(false);

    const row: ReportTableRow = {
      _rowId: '1',
      campos_modificados: 'Detalle\nEstado\nNombre',
      antes: 'Detalle: Anterior\nEstado: Activo\nNombre: Responsable',
      despues: 'Detalle: Nuevo\nEstado: Inactivo\nNombre: Responsable principal',
    };
    render(
      <div>
        {renderReportCell(resolvedAll.find(c => c.key === 'campos_modificados')!, row)}
        {renderReportCell(resolvedAll.find(c => c.key === 'antes')!, row)}
        {renderReportCell(resolvedAll.find(c => c.key === 'despues')!, row)}
      </div>,
    );
    const triggers = document.querySelectorAll('[data-audit-change-count="3"]');
    expect(triggers).toHaveLength(3);

    const filters = buildReportFilterDefinitions(template);
    const primaryNames = filters.filter(filter => filter.group !== 'additional').map(filter => filter.name);
    expect(primaryNames).toEqual([
      'dateFrom',
      'dateTo',
      'accion',
      'resultado',
    ]);
    const actionFilter = filters.find(filter => filter.name === 'accion');
    expect(actionFilter).toBeDefined();
    expect(actionFilter?.type).toBe('multi-select');
    expect(actionFilter?.group).not.toBe('additional');
    expect(actionFilter?.buscador).toBe(true);
    expect(actionFilter?.options?.some(option => option.group === 'Gestión de registros')).toBe(true);
    expect(actionFilter?.options?.some(option => option.group === 'Relaciones y asignaciones')).toBe(true);
    expect(actionFilter?.options?.some(option => option.group === 'Gobierno y aprobación')).toBe(true);
    const bajaOptions = (actionFilter?.options ?? []).filter(option => option.label === 'Baja de registro');
    expect(bajaOptions).toHaveLength(1);
    expect(filters.find(filter => filter.name === 'categoria')).toMatchObject({
      group: 'additional',
      section: 'Contexto del evento',
    });
    expect(filters.find(filter => filter.name === 'entidad')?.section).toBe('Contexto del evento');
    expect(filters.find(filter => filter.name === 'registro')?.section).toBe('Contexto del evento');
    expect(filters.find(filter => filter.name === 'usuario')?.section).toBe('Actores');
    expect(filters.find(filter => filter.name === 'resultado')?.group).toBeUndefined();
    expect(filters.find(filter => filter.name === 'severidad')?.group).toBe('additional');
    expect(filters.find(filter => filter.name === 'severidad')?.section).toBe('Diagnóstico');
    expect(filters.find(filter => filter.name === 'correlacion_tecnica')?.group).toBe('additional');
    expect(filters.some(filter => filter.name === 'column_accion')).toBe(false);
  });

  it('presenta Acción y Categoría con jerarquía de dos renglones y resalta los nombres de propiedades en Antes y Después', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    const columns = resolveReportTableColumns('AUD_ACTIVITY', template.columns, template.columns);
    const row: ReportTableRow = {
      _rowId: 'audit-1',
      accion: 'Modificación de registro',
      categoria: 'Cambio de datos',
      codigo: 'AUD000001',
      antes: 'Nombre: Anterior',
      despues: 'Nombre: Nuevo',
    };

    const { container } = render(
      <div>
        {renderReportCell(columns.find(column => column.key === 'accion')!, row)}
        {renderReportCell(columns.find(column => column.key === 'antes')!, row)}
        {renderReportCell(columns.find(column => column.key === 'despues')!, row)}
      </div>,
    );

    expect(screen.getByText('Modificación de registro').className).toContain('font-bold');
    expect(screen.getByText('Cambio de datos')).toBeTruthy();
    expect(screen.queryByText('AUD000001')).toBeNull();
    expect(container.querySelectorAll('strong').length).toBeGreaterThanOrEqual(2);
    expect(screen.getAllByText('Nombre:')).toHaveLength(2);
  });

  it('no inventa un subtítulo cuando la acción no posee categoría', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    const columns = resolveReportTableColumns('AUD_ACTIVITY', template.columns, template.columns);

    render(<>{renderReportCell(columns.find(column => column.key === 'accion')!, {
      _rowId: 'audit-without-code',
      accion: 'Modificación de registro',
    })}</>);

    expect(screen.getByText('Modificación de registro')).toBeTruthy();
    expect(screen.queryByText('Sin código')).toBeNull();
  });

  it('no extiende la negrita de Acción al resto de las columnas de Auditoría', () => {
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    const columns = resolveReportTableColumns('AUD_ACTIVITY', template.columns, template.columns);
    const row: ReportTableRow = {
      _rowId: 'audit-emphasis',
      categoria: 'Cambio de datos',
      entidad: 'Identidad',
      registro: 'Ana Benítez',
    };

    render(<div>
      {renderReportCell(columns.find(column => column.key === 'categoria')!, row)}
      {renderReportCell(columns.find(column => column.key === 'entidad')!, row)}
      {renderReportCell(columns.find(column => column.key === 'registro')!, row)}
    </div>);

    expect(screen.getByText('Cambio de datos').className).toContain('font-normal');
    expect(screen.getByText('Identidad').className).toContain('font-normal');
    expect(screen.getByText('Ana Benítez').className).toContain('font-normal');
  });

  it('abre desde Antes o Después una única comparación alineada de ambos valores', async () => {
    const user = userEvent.setup();
    const template = reportTemplates.find(item => item.code === 'AUD_ACTIVITY')!;
    const columns = resolveReportTableColumns('AUD_ACTIVITY', template.columns, template.columns);
    const row: ReportTableRow = {
      _rowId: 'audit-comparison',
      antes: 'Nombre: Anterior\nEstado: Activo',
      despues: 'Nombre: Nuevo\nEstado: Inactivo',
    };

    render(<>{renderReportCell(columns.find(column => column.key === 'antes')!, row)}</>);
    await user.hover(screen.getByRole('button', { name: /^Antes:/ }));

    expect(await screen.findByText('Comparación del cambio')).toBeTruthy();
    const comparison = screen.getByRole('table', { name: 'Valores antes y después' });
    expect(comparison.textContent).toContain('Propiedad');
    expect(comparison.textContent).toContain('Antes');
    expect(comparison.textContent).toContain('Después');
    expect(comparison.textContent).toContain('Nombre');
    expect(comparison.textContent).toContain('Anterior');
    expect(comparison.textContent).toContain('Nuevo');
    expect(comparison.textContent).toContain('Activo');
    expect(comparison.textContent).toContain('Inactivo');
  });
});
