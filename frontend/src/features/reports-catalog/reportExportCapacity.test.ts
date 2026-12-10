import { describe, expect, it } from 'vitest';
import { evaluateReportExportCapabilities, resolveReportExportFormat } from './reportExportCapacity';

describe('Capacidad de exportación compartida con el Worker', () => {
  it.each([[5001, 13], [5000, 21], [1001, 100]])('con %i filas y %i columnas sólo ofrece formatos admitidos por volumen', (rows, columns) => {
    const capacity = evaluateReportExportCapabilities(rows, columns);
    expect(capacity.availableFormats).toEqual(['EXCEL', 'CSV']);
    expect(capacity.message).not.toContain('HTML');
    expect(resolveReportExportFormat(capacity, 'HTML')).toBe('EXCEL');
    expect(resolveReportExportFormat(capacity, 'CSV')).toBe('CSV');
  });

  it.each(['HTML', 'CSV', 'JSON', 'TXT'])('conserva la selección válida %s cuando sólo se excede el ancho del PDF', (format) => {
    const capacity = evaluateReportExportCapabilities(20, 13);
    expect(capacity.availableFormats).toContain(format);
    expect(resolveReportExportFormat(capacity, format)).toBe(format);
    expect(capacity.message).not.toContain('se seleccionó');
  });

  it('conserva PDF en el límite permitido', () => {
    const capacity = evaluateReportExportCapabilities(5000, 12);
    expect(capacity.availableFormats).toContain('PDF');
    expect(resolveReportExportFormat(capacity, 'PDF')).toBe('PDF');
    expect(capacity.message).toBe('');
  });
});
