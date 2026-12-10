// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ArchivedReportPreview } from './ArchivedReportPreview';

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

it('muestra el error del archivo histórico cuando falla la carga de la ficha', () => {
  render(<ArchivedReportPreview
    run={null}
    loading={false}
    error={new Error('No se pudo cargar la ejecución.')}
    isWorkbook={false}
    sheet={0}
    onSheetChange={() => undefined}
    onPageChange={() => undefined}
  />);
  expect(screen.getByRole('alert').textContent).toContain('No se pudo cargar la ejecución.');
});

it('presenta el libro con navegación horizontal, numeración fija y selector contextual de hoja', () => {
  const onSheetChange = vi.fn();
  render(<ArchivedReportPreview
    run={{
      id: '11111111-1111-4111-8111-111111111111',
      runNumber: 'RPT-20261125-0001',
      reportCode: 'AUD_ACTIVITY',
      reportName: 'Auditoría de actividad',
      entityType: 'AuditLog',
      entityLabel: 'Evento de auditoría',
      format: 'EXCEL',
      status: 'Completed',
      contentType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    }}
    workbook={{
      sheetNames: ['Resumen', 'Resultados'],
      sheetIndex: 0,
      page: 1,
      pageSize: 25,
      total: 2,
      columnCount: 2,
      rows: [['Fecha', 'Usuario'], ['25/11/2026', 'admin']],
    }}
    loading={false}
    error={null}
    isWorkbook
    sheet={0}
    onSheetChange={onSheetChange}
    onPageChange={() => undefined}
  />);

  expect(screen.getByText('Hoja del libro')).toBeTruthy();
  expect(screen.getByRole('combobox', { name: 'Hoja del libro' }).textContent).toContain('Resumen');
  expect(screen.getByRole('region', { name: 'Tabla con navegación horizontal de columnas' })).toBeTruthy();
  expect(screen.getByText('#')).toBeTruthy();
  expect(screen.getByText('A')).toBeTruthy();
  expect(screen.getByText('B')).toBeTruthy();
  expect(screen.getByText('Fecha')).toBeTruthy();
  expect(screen.getByText('admin')).toBeTruthy();

  fireEvent.click(screen.getByRole('combobox', { name: 'Hoja del libro' }));
  fireEvent.click(screen.getByRole('option', { name: 'Resultados' }));
  expect(onSheetChange).toHaveBeenCalledWith(1);
});
