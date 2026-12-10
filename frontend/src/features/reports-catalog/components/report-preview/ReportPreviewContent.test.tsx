// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it } from 'vitest';
import { ReportPreviewContent } from './ReportPreviewContent';
import type { ReportPreview } from '../../reportsCatalogTypes';
import { systemTimeZoneQueryKey } from '@/services/systemTimeZone';

const commonProps = {
  loading: false,
  pendingColumns: [],
  sort: null,
  onSortChange: () => undefined,
  pagination: { page: 1, pageSize: 20, total: 0 },
  onPageChange: () => undefined,
};

afterEach(cleanup);

it('presenta HTML en un documento aislado en lugar de confundirlo con una exportación genérica', () => {
  const preview: ReportPreview = {
    kind: 'html',
    html: '<!doctype html><html><body><table><tr><td>Resultado</td></tr></table></body></html>',
    title: 'Reporte HTML',
    sourceCode: 'AUD_LOGIN',
    format: 'HTML',
    runNumber: 'R-1',
    status: 'Completed',
    columnCount: 1,
  };

  render(<ReportPreviewContent {...commonProps} preview={preview} reportCode="AUD_LOGIN" />);

  const frame = screen.getByTitle('Vista previa de Reporte HTML');
  expect(frame.getAttribute('sandbox')).toBe('');
  expect(frame.getAttribute('srcdoc')).toContain('<table>');
});

it('rechaza una respuesta sin contrato de columnas y no intenta inferirlo desde las filas', () => {
  const preview: ReportPreview = {
    kind: 'json',
    title: 'Reporte inválido',
    sourceCode: 'AUD_LOGIN',
    format: 'JSON',
    runNumber: 'R-2',
    status: 'Completed',
    columnCount: 0,
    data: {
      reportCode: 'AUD_LOGIN',
      title: 'Reporte inválido',
      generatedAt: '2026-11-04T12:00:00Z',
      timeZone: 'America/Buenos_Aires',
      kpis: {},
      columns: [],
      rows: [{ usuario: 'persona' }],
    },
  };

  render(<ReportPreviewContent {...commonProps} preview={preview} reportCode="AUD_LOGIN" />);

  expect(screen.getByText('El reporte no declaró las columnas de la vista.')).toBeTruthy();
  expect(screen.queryByText('persona')).toBeNull();
});

it('abre el detalle canónico de auditoría al seleccionar una fila del reporte', async () => {
  window.localStorage.setItem('sataxis:reports:horizontal-navigation-tour:v1', 'true');
  const detail = {
    row: {
      id: 'audit-1',
      timestamp: '2026-11-25T15:00:00Z',
      username: 'admin',
      action: 'Update',
      targetEntityType: 'Position',
      targetEntityPublicId: '11111111-1111-1111-1111-111111111111',
      result: 'Success',
      correlationId: 'corr-audit-1',
      category: 'CambioDatos',
      oldValuesJson: '{"name":"Anterior"}',
      newValuesJson: '{"name":"Nuevo"}',
      isDataChange: true,
    },
    changePresentation: {
      changes: [{ field: 'Nombre', before: 'Anterior', after: 'Nuevo', afterHasValue: true }],
      changePresentation: 'Comparison',
    },
  };
  const preview: ReportPreview = {
    kind: 'json',
    title: 'Auditoría de actividad',
    sourceCode: 'AUD_ACTIVITY',
    format: 'JSON',
    runNumber: 'consulta:AUD_ACTIVITY',
    status: 'Completed',
    columnCount: 2,
    data: {
      reportCode: 'AUD_ACTIVITY',
      title: 'Auditoría de actividad',
      generatedAt: '2026-11-25T15:01:00Z',
      timeZone: 'America/Buenos_Aires',
      kpis: {},
      columns: [
        { key: 'accion', label: 'Acción' },
        { key: 'resultado', label: 'Resultado' },
      ],
      rows: [{
        accion: 'Modificación de registro',
        resultado: 'Correcto',
        __audit_detail: JSON.stringify(detail),
      }],
    },
  };
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(systemTimeZoneQueryKey, {
    id: 'Argentina Standard Time',
    displayName: 'Buenos Aires',
    ianaId: 'America/Argentina/Buenos_Aires',
    currentUtcOffset: '-03:00',
    utcNow: '2026-11-25T15:00:00Z',
    localNow: '2026-11-25T12:00:00',
  });

  render(
    <MemoryRouter>
      <QueryClientProvider client={client}>
        <ReportPreviewContent {...commonProps} preview={preview} reportCode="AUD_ACTIVITY" />
      </QueryClientProvider>
    </MemoryRouter>,
  );

  await userEvent.setup().click(screen.getByText('Modificación de registro'));
  expect(await screen.findByText('Detalle de auditoría')).toBeTruthy();
  expect(screen.getByRole('tab', { name: 'Cambios' })).toBeTruthy();
});
