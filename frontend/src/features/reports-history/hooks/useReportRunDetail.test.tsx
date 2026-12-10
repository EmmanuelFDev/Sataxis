// @vitest-environment jsdom
import type { ReactNode } from 'react';
import { cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import * as catalog from '../../reports-catalog/api/reportsCatalogRepository';
import * as history from '../api/reportsHistoryRepository';
import { useReportRunDetail } from './useReportRunDetail';

vi.mock('@/features/reports-catalog/hooks/useReportAccess', () => ({ useCanDownloadReport: () => true }));

const run = {
  id: '11111111-1111-4111-8111-111111111111',
  runNumber: 'RPT-1',
  reportCode: 'ORG_STRUCTURE',
  reportName: 'Estructura organizativa',
  entityType: 'OrganizationUnit',
  entityLabel: 'Unidad organizativa',
  format: 'PDF',
  contentType: 'application/pdf',
  status: 'Completed',
};

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each([
  ['PDF', 'application/pdf', 'ORG_STRUCTURE'],
  ['PDF', 'text/html', 'CERT_CAMPAIGN_RESULTS'],
  ['HTML', 'text/html', 'APPROVAL_HISTORY'],
  ['CSV', 'text/csv', 'ACCESS_BY_PERSON'],
  ['JSON', 'application/json', 'CUSTOM_REPORT'],
  ['TXT', 'text/plain', 'ORG_PERSONNEL_BY_POSITION'],
])('abre el archivo histórico %s (%s, %s) sin consultar datos actuales', async (format, contentType, reportCode) => {
  vi.spyOn(history, 'loadReportRun').mockResolvedValue({ ...run, format, contentType, reportCode });
  const archived = new Blob(['contenido guardado'], { type: contentType });
  const download = vi.spyOn(history, 'downloadReportRun').mockResolvedValue(archived);
  const queryCurrent = vi.spyOn(catalog, 'queryReportPage');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) =>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>;

  const { result } = renderHook(() => useReportRunDetail(run.id), { wrapper });
  await waitFor(() => expect(result.current.artifactQuery.data).toBe(archived));
  expect(download).toHaveBeenCalledWith(run.id, expect.any(AbortSignal));
  expect(queryCurrent).not.toHaveBeenCalled();
  client.clear();
});

it.each([
  ['EXCEL', 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'],
  ['XLS', 'application/vnd.ms-excel'],
  ['XLSX', 'application/octet-stream'],
])('lee hojas y páginas del libro histórico %s sin consultar el origen del reporte', async (format, contentType) => {
  vi.spyOn(history, 'loadReportRun').mockResolvedValue({ ...run, format, contentType });
  const workbook = vi.spyOn(history, 'loadReportWorkbookPreview').mockResolvedValue({
    sheetNames: ['Resumen', 'Resultados'], sheetIndex: 0, page: 1, pageSize: 25,
    total: 1, columnCount: 1, rows: [['Histórico']],
  });
  const download = vi.spyOn(history, 'downloadReportRun');
  const queryCurrent = vi.spyOn(catalog, 'queryReportPage');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) =>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>;

  const { result } = renderHook(() => useReportRunDetail(run.id), { wrapper });
  await waitFor(() => expect(result.current.workbookQuery.data?.rows[0][0]).toBe('Histórico'));
  expect(workbook).toHaveBeenCalledWith(run.id, 0, 1, 25, expect.any(AbortSignal));
  expect(download).not.toHaveBeenCalled();
  expect(queryCurrent).not.toHaveBeenCalled();
  client.clear();
});

it('abre como documento una exportación Excel antigua guardada en HTML', async () => {
  vi.spyOn(history, 'loadReportRun').mockResolvedValue({ ...run, format: 'EXCEL', contentType: 'text/html', content: '<html>Histórico</html>' });
  const archived = new Blob(['<html>Histórico</html>'], { type: 'text/html' });
  vi.spyOn(history, 'downloadReportRun').mockResolvedValue(archived);
  const workbook = vi.spyOn(history, 'loadReportWorkbookPreview');
  const client = createSataxisQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) =>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>;

  const { result } = renderHook(() => useReportRunDetail(run.id), { wrapper });
  await waitFor(() => expect(result.current.artifactQuery.data).toBe(archived));
  expect(workbook).not.toHaveBeenCalled();
  client.clear();
});
