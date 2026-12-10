import { describe, expect, it } from 'vitest';
import { friendlyReportCode, reportRunMeta } from './reportRunPresentation';
import type { ReportRun } from './reportRunTypes';

describe('Nombre del historial de aprobaciones', () => {
  const run: ReportRun = {
    id: 'exportacion-prueba', runNumber: 'RPT-PRUEBA', reportCode: 'APPROVAL_HISTORY',
    reportName: 'Solicitudes de aprobación', entityType: 'ApprovalRequest', entityLabel: 'Solicitud de aprobación',
    format: 'PDF', status: 'Completed', contentType: 'text/html',
  };

  it('usa el nombre visible en la columna de reporte y como contexto por defecto', () => {
    expect(friendlyReportCode(run.reportCode)).toBe('Solicitudes de aprobación');
    expect(reportRunMeta(run).context).toBe('Solicitudes de aprobación');
  });

  it('conserva el nombre personalizado que acompaña a una exportación', () => {
    expect(reportRunMeta({ ...run, filtersJson: JSON.stringify({ customReportName: 'Aprobaciones de Auditoría' }) }).context)
      .toBe('Aprobaciones de Auditoría');
  });

  it('no expone el código interno del reporte en el scope cuando no hay ejecución externa', () => {
    const meta = reportRunMeta(run);
    expect(meta.scope).toBe('');
    expect(meta.scope).not.toContain('APPROVAL_HISTORY');
  });

  it('incluye prefijo legible de ejecución cuando existe un identificador de corrida', () => {
    const meta = reportRunMeta({
      ...run,
      filtersJson: JSON.stringify({ runId: 'run-123456789' }),
    });
    expect(meta.scope).toBe('Ejecución run-1234');
  });
});
