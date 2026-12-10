// @vitest-environment jsdom
import { act, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { beforeEach, expect, it, vi } from 'vitest';
import type { CampaignRow } from '../certificationProcessModel';
import type { EntityId } from '@/shared/entityId';
import { certificationProcessApi, type CertificationCampaignTablePage } from '../services/certificationProcessApi';
import { useCertificationCampaignsQuery } from './useCertificationCampaignsQuery';

vi.mock('../services/certificationProcessApi', () => ({ certificationProcessApi: { fetchCampaignTable: vi.fn() } }));

function row(id: string): CampaignRow {
  return {
    id: id as EntityId, rowVersion: 'AQ==', code: id, name: id, status: 'Draft', executionMode: 'RunNow',
    startDate: null, endDate: null, companyId: null, ownerPersonId: null, versionNumber: 1,
    recurrenceFrequency: '', recurrenceWeekDay: '', recurrenceDayMode: '', recurrenceDayOfMonth: null,
    recurrenceWeekOrdinal: '', recurrenceMonthInterval: 1, recurrenceMonth: null, recurrenceStartLocal: null,
    recurrenceEndLocalDate: null, recurrenceMaxOccurrences: null, recurrenceRevision: 0, recurrenceGeneratedOccurrences: 0,
    recurrenceStatus: '', nextOccurrenceAt: null, cronExpression: '', scheduleDescription: null,
    canEdit: true, editBlockReason: null, deletionPending: false, deletionTaskId: null, canDelete: true, deleteBlockReason: null,
  };
}
function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  return { client, wrapper };
}
beforeEach(() => vi.clearAllMocks());

it('pide filtros, orden y página al servidor y conserva sólo página y contexto explícito', async () => {
  const selected = row('seleccionada-fuera-de-pagina');
  vi.mocked(certificationProcessApi.fetchCampaignTable).mockImplementation(async request => ({
    items: [row('página-' + request.page)], contextItems: [selected], total: 225, page: request.page, pageSize: request.pageSize,
  }));
  const { wrapper, client } = setup();
  const hook = renderHook(() => useCertificationCampaignsQuery({ initialPageSize: 100, contextIds: [selected.id] }), { wrapper });
  await waitFor(() => expect(hook.result.current.items[0]?.id).toBe('página-1'));
  expect(hook.result.current.total).toBe(225);
  expect(hook.result.current.allCampaigns).toHaveLength(2);
  act(() => hook.result.current.onPageChange(2));
  await waitFor(() => expect(hook.result.current.items[0]?.id).toBe('página-2'));
  expect(hook.result.current.allCampaigns.some(item => item.id === selected.id)).toBe(true);
  act(() => hook.result.current.setSearch('  árbol'));
  await waitFor(() => expect(certificationProcessApi.fetchCampaignTable).toHaveBeenLastCalledWith(
    expect.objectContaining({ page: 1, pageSize: 100, search: 'árbol', contextIds: [selected.id] }), expect.any(AbortSignal)));
  act(() => hook.result.current.setStatusFilter('PendingExecution'));
  await waitFor(() => expect(certificationProcessApi.fetchCampaignTable).toHaveBeenLastCalledWith(
    expect.objectContaining({ status: 'PendingExecution' }), expect.any(AbortSignal)));
  act(() => hook.result.current.changeSort('code'));
  await waitFor(() => expect(certificationProcessApi.fetchCampaignTable).toHaveBeenLastCalledWith(
    expect.objectContaining({ sortBy: 'code', page: 1 }), expect.any(AbortSignal)));
  hook.unmount(); client.clear();
});

it('cancela la página sustituida y no confunde el contexto anterior con una eliminación mientras carga', async () => {
  let resolveNext!: (page: CertificationCampaignTablePage) => void;
  const signals: AbortSignal[] = [];
  const selected = row('detalle');
  vi.mocked(certificationProcessApi.fetchCampaignTable).mockImplementation(async (request, signal) => {
    if (signal) signals.push(signal);
    if (request.page === 1) return { items: [row('primera')], contextItems: [selected], total: 250, page: 1, pageSize: 100 };
    return new Promise(resolve => { resolveNext = resolve; });
  });
  const { wrapper, client } = setup();
  const hook = renderHook(() => useCertificationCampaignsQuery({ initialPageSize: 100, contextIds: [selected.id] }), { wrapper });
  await waitFor(() => expect(hook.result.current.loading).toBe(false));
  act(() => hook.result.current.onPageChange(2));
  await waitFor(() => expect(signals).toHaveLength(2));
  expect(hook.result.current.loading).toBe(true);
  expect(hook.result.current.allCampaigns.some(item => item.id === selected.id)).toBe(true);
  act(() => hook.result.current.onPageChange(3));
  await waitFor(() => expect(signals[1].aborted).toBe(true));
  await act(async () => resolveNext({ items: [row('tercera')], contextItems: [selected], total: 250, page: 3, pageSize: 100 }));
  await waitFor(() => expect(hook.result.current.items[0]?.id).toBe('tercera'));
  hook.unmount(); client.clear();
});
