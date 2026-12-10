// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getReportDefinitions } from '../api/reportsCatalogRepository';
import { reportTemplates } from '../reportCatalogDefinitions';
import type { ReportDefinition } from '../reportsCatalogTypes';
import { useReportDefinitionsQuery } from './useReportDefinitionsQuery';

vi.mock('../api/reportsCatalogRepository', () => ({ getReportDefinitions: vi.fn() }));
vi.mock('./useReportAccess', () => ({ useReportAccess: () => ({
  reports: permittedReports,
  query: { isLoading: false },
}) }));
let permittedReports: { code: string; canExport: boolean }[] = [];
const clients: QueryClient[] = [];
const definition = (code: string, overrides: Partial<ReportDefinition> = {}): ReportDefinition => ({
  id: code, code, name: code, isActive: true, isDeleted: false,
  deletionPending: false, governedOperations: [], ...overrides,
});

function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}

beforeEach(() => {
  vi.resetAllMocks();
  permittedReports = reportTemplates.map(template => ({ code: template.code, canExport: true }));
  vi.mocked(getReportDefinitions).mockResolvedValue([
    definition('AUD_LOGIN', { isActive: false }),
    definition('APPROVAL_HISTORY', { isDeleted: true }),
  ]);
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); });

it('consulta sólo los códigos de plantillas y conserva overrides inactivos o eliminados', async () => {
  const { result } = renderHook(() => useReportDefinitionsQuery(), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isLoading).toBe(false));
  expect(getReportDefinitions).toHaveBeenCalledWith(reportTemplates.map(template => template.code), expect.any(AbortSignal));
  expect(result.current.availableTemplates.some(template => template.code === 'AUD_LOGIN')).toBe(false);
  expect(result.current.availableTemplates.some(template => template.code === 'APPROVAL_HISTORY')).toBe(false);
  expect(result.current.availableTemplates.some(template => template.code === 'AUD_ACTIVITY')).toBe(true);
});

it('la invalidación del catálogo refresca también su metadata acotada', async () => {
  const { result } = renderHook(() => useReportDefinitionsQuery(), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isLoading).toBe(false));
  vi.mocked(getReportDefinitions).mockResolvedValue([]);
  await act(async () => { await clients[0].invalidateQueries({ queryKey: DOMAIN_QUERIES.reportDefinitions.keys.table }); });
  await waitFor(() => expect(result.current.availableTemplates.some(template => template.code === 'AUD_LOGIN')).toBe(true));
  expect(getReportDefinitions).toHaveBeenCalledTimes(2);
});

it('excluye una fuente sin permiso de la lista visible, del enlace directo y de la solicitud de metadata', async () => {
  permittedReports = [{ code: 'AUD_LOGIN', canExport: false }];
  vi.mocked(getReportDefinitions).mockResolvedValue([]);
  const { result } = renderHook(() => useReportDefinitionsQuery(), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isLoading).toBe(false));
  expect(result.current.accessibleTemplates.map(template => template.code)).toEqual(['AUD_LOGIN']);
  expect(result.current.exportableCodes).toEqual([]);
  expect(getReportDefinitions).toHaveBeenCalledWith(['AUD_LOGIN'], expect.any(AbortSignal));
});
