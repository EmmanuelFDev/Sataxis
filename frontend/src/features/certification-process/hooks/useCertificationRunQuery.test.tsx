// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { CertificationCampaignRunLiveResultDto, CertificationCampaignRunResultDto, CertificationCampaignRunSummaryDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { useCertificationRunQuery } from './useCertificationRunQuery';

const subscribe = vi.hoisted(() => vi.fn(() => () => {}));
vi.mock('@/shared/governed-operations/ExecutionQueueRealtimeProvider', () => ({ useExecutionQueueRealtime: () => subscribe }));
vi.mock('../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: { fetchRunProgress: vi.fn(), fetchRunDetail: vi.fn() } }));

const runId = '00000000-0000-0000-0000-000000000001' as EntityId;
const run: CertificationCampaignRunSummaryDto = {
  id: runId, campaignId: '00000000-0000-0000-0000-000000000002' as EntityId,
  campaignName: 'Campaña seleccionada', code: 'PRUEBA', runNumber: '1', executionQueueItemId: null,
  status: 'Completed', startedAt: '2026-11-01T00:00:00Z', finishedAt: '2026-11-01T00:01:00Z',
  totalItems: 0, accessCount: 0, incidentCount: 0, compliantAccessCount: 0, compliantCount: 0,
  missingCount: 0, excessCount: 0, orphanCount: 0, forbiddenCount: 0, remediationCount: 0,
  evaluationVersion: '1', message: '', evaluatedCount: 0, notEvaluableCount: 0, evidenceStatus: 'Available',
  availableEvidenceSourceCount: 0, unavailableEvidenceSourceCount: 0, retryOfRunId: null, deviationCount: 7,
  systemTimeZoneId: 'UTC', verifiedAt: null, verificationComment: '', canVerify: false, rowVersion: '',
};
const live: CertificationCampaignRunLiveResultDto = { run, events: [], eventDetails: [], campaignScope: null, progress: null };
const detail: CertificationCampaignRunResultDto = {
  run, evaluations: [], accessDeviations: [], remediations: [], events: [], evidenceSources: [],
  certificationEvidencePackage: null, campaignScope: null, personResults: [], eventDetails: [],
};
const clients: QueryClient[] = [];
function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  clients.push(client);
  return ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(certificationExecutionsApi.fetchRunProgress).mockResolvedValue(live);
  vi.mocked(certificationExecutionsApi.fetchRunDetail).mockResolvedValue(detail);
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); });

it('el alcance consulta nombre y cantidad sin descargar evaluaciones, incluso al refrescar', async () => {
  const { result } = renderHook(() => useCertificationRunQuery(runId, { includeDetail: false }), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.fullySynchronized).toBe(true));
  expect(result.current.run?.campaignName).toBe('Campaña seleccionada');
  expect(result.current.run?.deviationCount).toBe(7);
  expect(result.current.detail).toBeNull();
  expect(result.current.loading).toBe(false);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
  await act(async () => { await result.current.refetch(); });
  expect(certificationExecutionsApi.fetchRunProgress).toHaveBeenCalledTimes(2);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('conserva la lectura completa para los consumidores que la solicitan', async () => {
  const { result } = renderHook(() => useCertificationRunQuery(runId), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.fullySynchronized).toBe(true));
  expect(certificationExecutionsApi.fetchRunDetail).toHaveBeenCalledWith(runId, expect.any(AbortSignal));
  expect(result.current.detail).toEqual(detail);
});

it('el alcance no mantiene un observador sobre un detalle completo que ya estaba en caché', async () => {
  const Wrapper = wrapper();
  const client = clients[clients.length - 1];
  const key = DOMAIN_QUERIES.certificationCampaignRuns.keys.item(runId);
  client.setQueryData(key, detail);
  const { result } = renderHook(() => useCertificationRunQuery(runId, { includeDetail: false }), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.fullySynchronized).toBe(true));
  expect(client.getQueryCache().find({ queryKey: key, exact: true })?.getObserversCount()).toBe(0);
  expect(result.current.detail).toBeNull();
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('espera el fin de una ejecución activa sin iniciar luego una descarga completa del alcance', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunProgress).mockResolvedValueOnce({ ...live, run: { ...run, status: 'Running', finishedAt: null } });
  const { result } = renderHook(() => useCertificationRunQuery(runId, { includeDetail: false }), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.isActive).toBe(true));
  expect(result.current.loading).toBe(true);
  expect(result.current.fullySynchronized).toBe(false);
  await act(async () => { await result.current.refetch(); });
  await waitFor(() => expect(result.current.fullySynchronized).toBe(true));
  expect(result.current.loading).toBe(false);
  expect(result.current.run?.status).toBe('Completed');
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});
