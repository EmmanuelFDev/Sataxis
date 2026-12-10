// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { systemTimeZoneQueryKey } from '@/services/systemTimeZone';
import * as reportsRepository from '../api/reportsCatalogRepository';
import { ReportsCatalogPage } from './ReportsCatalogPage';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

it.each([
  { code: 'PLATFORM_CHANGE_EVIDENCE', scope: '' },
  { code: 'CERT_CAMPAIGN_RESULTS', scope: '&runId=11111111-1111-4111-8111-111111111111' },
])('actualiza $code con la consulta y la página vigentes', async ({ code, scope }) => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(systemTimeZoneQueryKey, { ianaId: 'UTC' });
  vi.spyOn(reportsRepository, 'getReportDefinitions').mockResolvedValue([]);
  const columns = [{ key: 'detalle', label: 'Detalle' }];
  const query = vi.spyOn(reportsRepository, 'queryReportPage').mockImplementation(async request => ({
    reportCode: request.reportCode,
    title: code,
    generatedAt: '2026-11-11T12:00:00Z',
    timeZone: 'UTC',
    columns,
    availableColumns: columns,
    items: [{ detalle: 'Resultado' }],
    kpis: {},
    total: 60,
    page: request.page,
    pageSize: request.pageSize,
  }));
  const requestExport = vi.spyOn(reportsRepository, 'requestReportExport');

  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[`/reports/view?template=${code}${scope}`]}>
        <ReportsCatalogPage />
      </MemoryRouter>
    </QueryClientProvider>,
  );

  const user = userEvent.setup();
  await user.click(await screen.findByRole('button', { name: 'Ir a la página siguiente' }));
  await waitFor(() => expect(query.mock.lastCall?.[0].page).toBe(2));
  const lastRequest = query.mock.lastCall?.[0];
  const requestCount = query.mock.calls.length;
  if (scope) expect(lastRequest?.filtersJson).toContain('11111111-1111-4111-8111-111111111111');

  await user.click(await screen.findByRole('button', { name: 'Actualizar' }));
  await waitFor(() => expect(query).toHaveBeenCalledTimes(requestCount + 1));
  expect(query.mock.lastCall?.[0]).toEqual(lastRequest);
  expect(requestExport).not.toHaveBeenCalled();
  client.clear();
});
