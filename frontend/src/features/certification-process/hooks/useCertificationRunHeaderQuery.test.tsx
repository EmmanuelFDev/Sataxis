// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { PropsWithChildren } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { CertificationCampaignRunHeaderDto, CertificationCampaignRunLiveResultDto, CertificationCampaignRunResultDto, CertificationCampaignRunSummaryDto } from '../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../services/certificationExecutionsApi';
import { useCertificationRunHeaderQuery } from './useCertificationRunHeaderQuery';

const subscribe = vi.hoisted(() => vi.fn(() => () => {}));
vi.mock('@/shared/governed-operations/ExecutionQueueRealtimeProvider', () => ({ useExecutionQueueRealtime: () => subscribe }));
vi.mock('../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: {
  fetchRunProgress: vi.fn(), fetchRunDetail: vi.fn(), fetchRunHeader: vi.fn(),
} }));
const runId = '00000000-0000-0000-0000-000000000001' as EntityId;
const run: CertificationCampaignRunSummaryDto = {
  id: runId, campaignId: '00000000-0000-0000-0000-000000000002' as EntityId,
  campaignName: 'Campaña histórica', code: 'PRUEBA', runNumber: '1', executionQueueItemId: null,
  status: 'Completed', startedAt: '2026-11-01T00:00:00Z', finishedAt: '2026-11-01T00:01:00Z',
  totalItems: 50_000, accessCount: 50_000, incidentCount: 2, compliantAccessCount: 49_998, compliantCount: 49_998,
  missingCount: 0, excessCount: 0, orphanCount: 0, forbiddenCount: 0, remediationCount: 0,
  evaluationVersion: '1', message: '', evaluatedCount: 49_998, notEvaluableCount: 2, evidenceStatus: 'Available',
  availableEvidenceSourceCount: 1, unavailableEvidenceSourceCount: 0, retryOfRunId: null, deviationCount: 0,
  systemTimeZoneId: 'UTC', verifiedAt: null, verificationComment: '', canVerify: false, rowVersion: 'AAAAAAE=',
};
const live: CertificationCampaignRunLiveResultDto = { run, events: [], eventDetails: [], campaignScope: null, progress: null };
const header: CertificationCampaignRunHeaderDto = {
  run, scopeSelectionSummary: null, campaignScope: null, evidenceSources: [], certificationEvidencePackage: null,
  findingSeverities: { critical: 0, high: 0, medium: 0, low: 0 },
  overview: { totalPeople: 1000, certifiedPeople: 999, peopleWithFindings: 0, coverageIncompletePeople: 1,
    noApplicableAccessPeople: 0, completelyEvaluatedPeople: 999, totalAccesses: 50_000, evaluatedAccesses: 49_998,
    compliantAccesses: 49_998, accessFindings: 0, notEvaluableAccesses: 2, notApplicableAccesses: 0,
    missingAccesses: 0, excessAccesses: 0, forbiddenAccesses: 0, orphanAccesses: 0, unmappedAccesses: 0,
    nonAccessFindings: 0, completeEvidenceSources: 1, partialEvidenceSources: 0, unavailableEvidenceSources: 0,
    notApplicableEvidenceSources: 0, incidentCount: 2 },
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
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue(header);
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); });

it('recupera cabecera y versión de concurrencia sin observar ni descargar la ejecución completa', async () => {
  const Wrapper = wrapper();
  const client = clients[0];
  const fullKey = DOMAIN_QUERIES.certificationCampaignRuns.keys.item(runId);
  client.setQueryData<CertificationCampaignRunResultDto>(fullKey, { run, evaluations: [], accessDeviations: [],
    remediations: [], events: [], evidenceSources: [], certificationEvidencePackage: null, campaignScope: null,
    personResults: [], eventDetails: [] });
  const { result } = renderHook(() => useCertificationRunHeaderQuery(runId), { wrapper: Wrapper });
  await waitFor(() => expect(result.current.header).toEqual(header));
  expect(result.current.run?.rowVersion).toBe(run.rowVersion);
  expect(result.current.loading).toBe(false);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
  expect(client.getQueryCache().find({ queryKey: fullKey, exact: true })?.getObserversCount()).toBe(0);
  await act(async () => { await result.current.refetch(); });
  expect(certificationExecutionsApi.fetchRunHeader).toHaveBeenCalledTimes(2);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('espera el cierre de la ejecución activa y luego solicita sólo su cabecera', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunProgress).mockResolvedValueOnce({ ...live, run: { ...run, status: 'Running', finishedAt: null } });
  const { result } = renderHook(() => useCertificationRunHeaderQuery(runId), { wrapper: wrapper() });
  await waitFor(() => expect(result.current.run?.status).toBe('Running'));
  expect(result.current.header).toBeNull();
  expect(certificationExecutionsApi.fetchRunHeader).not.toHaveBeenCalled();
  await act(async () => { await result.current.refetch(); });
  await waitFor(() => expect(result.current.header).toEqual(header));
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});
