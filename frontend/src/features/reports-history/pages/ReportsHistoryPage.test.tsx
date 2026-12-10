// @vitest-environment jsdom
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import * as repository from '../api/reportsHistoryRepository';
import { hasDownloadableEvidence, isFailedReportRun } from '../domain/reportRunPresentation';
import type { ReportRun } from '../domain/reportRunTypes';
import { ReportsHistoryPage } from './ReportsHistoryPage';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: (key: string) => ['ReportRun.Read', 'ReportRun.Download'].includes(key),
}));
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('el KPI cuenta estados Failed sin clasificar una cancelación como fallo ni habilitar su descarga', async () => {
  const rows: ReportRun[] = ['Cancelled', 'Failed', 'Completed', 'Running'].map((status, index) => ({
    id: `11111111-1111-4111-8111-${String(index + 1).padStart(12, '0')}`,
    runNumber: `RPT-${index + 1}`, reportCode: 'APPROVAL_HISTORY', format: 'PDF',
    reportName: 'Solicitudes de aprobación', entityType: 'ApprovalRequest', entityLabel: 'Solicitud de aprobación',
    contentType: 'application/pdf', status, error: status === 'Cancelled' ? 'Cancelación solicitada.' : '',
  }));
  vi.spyOn(repository, 'listReportRuns').mockResolvedValue({
    items: rows,
    total: rows.length,
    page: 1,
    pageSize: 10,
    entityOptions: [{ value: 'ApprovalRequest', label: 'Solicitud de aprobación' }],
  });
  const client = createSataxisQueryClient();
  render(<MemoryRouter><QueryClientProvider client={client}><ReportsHistoryPage /></QueryClientProvider></MemoryRouter>);
  await waitFor(() => expect(repository.listReportRuns).toHaveBeenCalled());
  const metric = await screen.findByText('Fallidas en página');
  await waitFor(() => expect(within(metric.parentElement!).getByText('1')).toBeTruthy());
  expect(isFailedReportRun(rows[0])).toBe(true); // Conserva el guard operativo que impide descargarla.
  expect(hasDownloadableEvidence(rows[0])).toBe(false);

  const pendingTasksHeader = screen.getByText('Tareas pendientes');
  const statusHeader = screen.getByText('Estado');
  expect(pendingTasksHeader.compareDocumentPosition(statusHeader) & Node.DOCUMENT_POSITION_FOLLOWING).not.toBe(0);

  client.clear();
});
