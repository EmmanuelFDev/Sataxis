// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { CertificationCampaignRunHeaderDto, CertificationCampaignRunSummaryDto } from '../../domain/certificationExecution.types';
import { certificationExecutionsApi } from '../../services/certificationExecutionsApi';
import { CertificationRunDetailView } from './CertificationRunDetailView';

const navigate = vi.hoisted(() => vi.fn());
const verify = vi.hoisted(() => vi.fn());
const permissions = vi.hoisted(() => new Set<string>());
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'actor', roles: [] } }),
  useResourcePermission: (key: string) => permissions.has(key) }));
vi.mock('@/shared/hooks/useEntityNavigation', () => ({ useEntityNavigation: () => navigate }));
vi.mock('@/shared/governed-operations/ExecutionQueueRealtimeProvider', () => ({ useExecutionQueueRealtime: () => () => () => {} }));
vi.mock('@/features/access-approval-policy/hooks/useGeneralOperationReasonMode', () => ({
  useGeneralOperationReasonMode: () => ({ mode: 'Optional', isReady: true }),
}));
vi.mock('../../hooks/useCertificationRunMutations', () => ({ useCertificationRunMutations: () => ({
  verifyRunMutation: { isPending: false, mutateAsync: verify },
  retryFailedSourcesMutation: { isPending: false, mutateAsync: vi.fn() },
}) }));
vi.mock('./CertificationPdfExportAction', () => ({ CertificationPdfExportAction: () => null }));
vi.mock('./CertificationRemediationBatchAction', () => ({ CertificationRemediationBatchAction: () => null }));
vi.mock('./tabs/CertificationRunSummaryQuery', () => ({ CertificationRunSummaryQuery: ({ header }: { header: CertificationCampaignRunHeaderDto }) =>
  <div>Resumen paginado: {header.run.campaignName}</div> }));
vi.mock('./tabs/CertificationRunFindingsQuery', () => ({ CertificationRunFindingsQuery: ({ runId }: { runId: EntityId }) =>
  <div>Desvíos paginados: {runId}</div> }));
vi.mock('./tabs/CertificationRunIncidentsTab', () => ({ CertificationRunIncidentsTab: ({ runId }: { runId: EntityId }) =>
  <div>Incidencias paginadas: {runId}</div> }));
vi.mock('../../services/certificationExecutionsApi', () => ({ certificationExecutionsApi: {
  fetchRunProgress: vi.fn(), fetchRunHeader: vi.fn(), fetchRunDetail: vi.fn(),
} }));

const runId = '00000000-0000-0000-0000-000000000001' as EntityId;
const run: CertificationCampaignRunSummaryDto = {
  id: runId, campaignId: '00000000-0000-0000-0000-000000000002' as EntityId,
  campaignName: 'Campaña histórica', code: 'PRUEBA', runNumber: '1', executionQueueItemId: null,
  status: 'Completed', startedAt: '2026-11-01T00:00:00Z', finishedAt: '2026-11-01T00:01:00Z',
  totalItems: 500_000, accessCount: 500_000, incidentCount: 2, compliantAccessCount: 499_998, compliantCount: 499_998,
  missingCount: 0, excessCount: 0, orphanCount: 0, forbiddenCount: 0, remediationCount: 0,
  evaluationVersion: '1', message: '', evaluatedCount: 499_998, notEvaluableCount: 2, evidenceStatus: 'Available',
  availableEvidenceSourceCount: 1, unavailableEvidenceSourceCount: 0, retryOfRunId: null, deviationCount: 0,
  systemTimeZoneId: 'UTC', verifiedAt: null, verificationComment: '', canVerify: false, rowVersion: 'AAAAAAE=',
};
const header: CertificationCampaignRunHeaderDto = {
  run, scopeSelectionSummary: null, campaignScope: null, evidenceSources: [], certificationEvidencePackage: null,
  findingSeverities: { critical: 0, high: 1, medium: 0, low: 0 },
  overview: { totalPeople: 1000, certifiedPeople: 999, peopleWithFindings: 0, coverageIncompletePeople: 1,
    noApplicableAccessPeople: 0, completelyEvaluatedPeople: 999, totalAccesses: 500_000, evaluatedAccesses: 499_998,
    compliantAccesses: 499_998, accessFindings: 0, notEvaluableAccesses: 2, notApplicableAccesses: 0,
    missingAccesses: 0, excessAccesses: 0, forbiddenAccesses: 0, orphanAccesses: 0, unmappedAccesses: 0,
    nonAccessFindings: 0, completeEvidenceSources: 1, partialEvidenceSources: 0, unavailableEvidenceSources: 0,
    notApplicableEvidenceSources: 0, incidentCount: 2 },
};
const clients: QueryClient[] = [];
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client);
  return render(<MemoryRouter><QueryClientProvider client={client}>
    <CertificationRunDetailView runId={runId} enableFirstVisitTour={false} />
    <SataxisDialogHost />
  </QueryClientProvider></MemoryRouter>);
}
beforeEach(() => {
  vi.resetAllMocks();
  permissions.clear();
  permissions.add('CertificationCampaignRun.Verify').add('CertificationCampaignRun.RetryFailedSources');
  verify.mockResolvedValue(undefined);
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query, onchange: null,
    addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } }));
  vi.mocked(certificationExecutionsApi.fetchRunProgress).mockResolvedValue({ run, progress: null });
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue(header);
  vi.mocked(certificationExecutionsApi.fetchRunDetail).mockRejectedValue(new Error('No descargar el detalle completo.'));
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.unstubAllGlobals(); });

it('abre la ficha y cambia de pestaña con cabecera y consultas independientes, sin descargar Ítems', async () => {
  permissions.add('AccessDeviation.Read');
  mount();
  await screen.findByText('Resumen paginado: Campaña histórica');
  fireEvent.click(screen.getByRole('tab', { name: 'Desvíos (0)' }));
  await screen.findByText(`Desvíos paginados: ${runId}`);
  fireEvent.click(screen.getByRole('tab', { name: 'Incidencias (2)' }));
  await screen.findByText(`Incidencias paginadas: ${runId}`);
  // También conservar la navegación cuando hay casos aunque el contador de
  // resultados del Ítem sea cero: las severidades se obtienen de esos casos.
  fireEvent.click(screen.getByRole('button', { name: 'Ir a desvíos' }));
  expect(navigate).toHaveBeenCalledWith(expect.objectContaining({ pathname: '/accessdeviations',
    selection: [['tab', 'deviations'], ['runId', runId]] }));
  expect(certificationExecutionsApi.fetchRunHeader).toHaveBeenCalledWith(runId, expect.any(AbortSignal));
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('conserva los hallazgos de Certificación sin ofrecer la ficha de Desvíos ni el trabajo del Worker', async () => {
  const restrictedRun = { ...run, deviationCount: 1, executionQueueItemId: runId };
  vi.mocked(certificationExecutionsApi.fetchRunProgress).mockResolvedValue({ run: restrictedRun, progress: null });
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue({ ...header, run: restrictedRun });
  mount();
  await screen.findByText('Resumen paginado: Campaña histórica');
  expect(screen.queryByRole('button', { name: 'Ir a desvíos' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Ir al trabajo del Worker' })).toBeNull();
  fireEvent.click(screen.getByRole('tab', { name: 'Desvíos (1)' }));
  await screen.findByText(`Desvíos paginados: ${runId}`);
  expect(navigate).not.toHaveBeenCalled();
});

it('permite reintentar un error de cabecera sin activar la ruta de ejecución completa', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockRejectedValueOnce(new Error('Fallo temporal de cabecera'));
  mount(); await screen.findByText('Fallo temporal de cabecera');
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await waitFor(() => expect(screen.queryByText('Resumen paginado: Campaña histórica')).not.toBeNull());
  expect(certificationExecutionsApi.fetchRunHeader).toHaveBeenCalledTimes(2);
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('conserva el Motivo y la versión de verificación abierta aunque se refresque la cabecera', async () => {
  const pending: CertificationCampaignRunHeaderDto = { ...header, run: { ...run, status: 'PendingVerification', canVerify: true } };
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue(pending);
  mount(); await screen.findByText('Resumen paginado: Campaña histórica');
  fireEvent.click(screen.getByRole('button', { name: 'Verificar ejecución' }));
  const dialog = await screen.findByRole('dialog', { name: 'Verificar ejecución' });
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Motivo de verificación conservado' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect((within(dialog).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo de verificación conservado');
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockRejectedValue(new Error('Error al actualizar cabecera'));
  await act(async () => { await clients[0].refetchQueries({ queryKey: DOMAIN_QUERIES.certificationCampaignRuns.keys.header(runId), exact: true }); });
  await screen.findByText('Error al actualizar cabecera');
  expect(dialog.isConnected).toBe(true);
  expect((within(dialog).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo de verificación conservado');
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue(pending);
  await act(async () => { clients[0].setQueryData(DOMAIN_QUERIES.certificationCampaignRuns.keys.header(runId),
    { ...pending, run: { ...pending.run, rowVersion: 'VERSION-MAS-RECIENTE' } }); });
  expect((within(dialog).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo de verificación conservado');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Verificar' }));
  await waitFor(() => expect(verify).toHaveBeenCalledWith({ runId, comment: 'Motivo de verificación conservado', rowVersion: run.rowVersion }));
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});

it('una verificación fallida conserva el Motivo y permite rechazar o aceptar su descarte', async () => {
  vi.mocked(certificationExecutionsApi.fetchRunHeader).mockResolvedValue({ ...header,
    run: { ...run, status: 'PendingVerification', canVerify: true } });
  verify.mockRejectedValue(new Error('La versión cambió; revise la ejecución antes de verificar.'));
  mount(); await screen.findByText('Resumen paginado: Campaña histórica');
  fireEvent.click(screen.getByRole('button', { name: 'Verificar ejecución' }));
  const dialog = await screen.findByRole('dialog', { name: 'Verificar ejecución' });
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Motivo pendiente tras el error' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Verificar' }));
  await within(dialog).findByText('La versión cambió; revise la ejecución antes de verificar.');
  expect(dialog.isConnected).toBe(true);
  expect((within(dialog).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo pendiente tras el error');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
  let discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull());
  expect(dialog.isConnected).toBe(true);
  expect((within(dialog).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo pendiente tras el error');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(within(discard).getByRole('button', { name: /Descartar/ }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Verificar ejecución' })).toBeNull());
  expect(certificationExecutionsApi.fetchRunDetail).not.toHaveBeenCalled();
});
