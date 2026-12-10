// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { lazy, StrictMode, Suspense, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Link, MemoryRouter, Outlet, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { BreadcrumbActions, BreadcrumbActionsPending, BreadcrumbActionsProvider, useBreadcrumbActions } from '../Breadcrumbs/Breadcrumbs';
import { DetailActions } from './SplitHeaderButton';
import { SplitLayout } from './SplitLayout';
import { useModalManager } from './useModalManager';
import { MainLayout } from '@/layouts/MainLayout';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { CertificationExecutionsPage } from '@/features/certification-process/pages/CertificationExecutionsPage';
import { certificationExecutionsApi } from '@/features/certification-process/services/certificationExecutionsApi';
import type { CampaignRunRow } from '@/features/certification-process/domain/certificationExecution.types';
import * as dashboard from '@/features/dashboard/api/dashboardRepository';
import { ExecutionQueueRealtimeProvider } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
const sidebarRender = vi.hoisted(() => vi.fn());
vi.mock('@/layouts/Sidebar', () => ({ Sidebar: () => { sidebarRender(); return null; } }));
vi.mock('@/features/notifications/NotificationBell', () => ({ NotificationBell: () => null }));
vi.mock('@/features/notifications/NotificationCenterProvider', () => ({
  NotificationCenterProvider: ({ children }: { children: ReactNode }) => children,
}));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null, sessionExpired: false, loginEventId: null }),
}));
vi.mock('@/services/systemTimeZone', async importOriginal => ({
  ...await importOriginal<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => ({ data: { ianaId: 'UTC', utcNow: '2026-11-04T18:00:00Z' } }),
}));

const runningRun: CampaignRunRow = {
  id: 'primera', campaignId: 'campaña', campaignName: 'Cajeros', code: 'CRT-QA', runNumber: 'CERT-QA',
  executionQueueItemId: 'trabajo', status: 'Running', startedAt: '2026-11-04T18:00:00Z', finishedAt: null,
  totalItems: 0, accessCount: 0, incidentCount: 0, compliantAccessCount: 0, compliantCount: 0, missingCount: 0,
  excessCount: 0, orphanCount: 0, forbiddenCount: 0, remediationCount: 0, evaluationVersion: '', message: '',
  evaluatedCount: 0, notEvaluableCount: 0, evidenceStatus: 'Pending', availableEvidenceSourceCount: 0,
  unavailableEvidenceSourceCount: 0, retryOfRunId: null, deviationCount: 0, systemTimeZoneId: '',
  verifiedAt: null, verificationComment: '', canVerify: false, rowVersion: 'original',
};

type Execution = { id: string; name: string; status: 'Running' | 'PendingVerification' };
const first: Execution = { id: 'primera', name: 'Cajeros', status: 'Running' };
const second: Execution = { id: 'segunda', name: 'Cajeros inverso', status: 'PendingVerification' };

function Shell() {
  const context = useBreadcrumbActions();
  const navigate = useNavigate();
  const onBack = context?.onBack;
  const title = context?.title;
  const setItems = context?.setItems;
  const items = useMemo(() => [
    { label: 'Campañas ejecutadas', onClick: onBack ?? (() => navigate('/certification-campaigns')) },
    ...(title ? [{ label: title }] : []),
  ], [navigate, onBack, title]);
  useEffect(() => { setItems?.(items); }, [items, setItems]);
  return <>
    <nav aria-label="Acciones de la campaña">
      <button onClick={onBack ?? undefined}>Volver a campañas</button>
      <span>{title}</span>
      {context?.actions}
    </nav>
    <Outlet />
  </>;
}

function ExecutionDetail({ execution }: { execution: Execution }) {
  return <>
    {execution.status === 'PendingVerification' && <DetailActions>
      <button>Verificar {execution.name}</button>
    </DetailActions>}
    <p>{execution.status === 'Running' ? 'Capturando evidencia' : `Resultado de ${execution.name}`}</p>
  </>;
}

function Executions() {
  const manager = useModalManager<Execution>('view', first);
  const [runs, setRuns] = useState([first, second]);
  return <>
    <button onClick={() => setRuns(current => current.map(run => ({ ...run })))}>Actualizar progreso</button>
    <button onClick={() => setRuns(current => current.map(run => ({ ...run, status: 'PendingVerification' as const })))}>Finalizar ejecución</button>
    <button onClick={() => { void manager.openView(second); }}>Abrir segunda ejecución</button>
    <SplitLayout<Execution>
      layoutMode="fullscreen" manager={manager} rows={runs} columns={[]} total={runs.length}
      getRowId={row => row.id} getItemTitle={row => row.name}
      onSelect={() => {}}
      editSlot={run => <ExecutionDetail key={run.id} execution={runs.find(current => current.id === run.id) ?? run} />}
      editTitle={manager.selectedItem?.name}
    />
  </>;
}

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: false, media: query, addListener: vi.fn(), removeListener: vi.fn(),
    addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn(),
  }));
  vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
});

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function mount() {
  return render(<StrictMode><MemoryRouter initialEntries={['/certification-campaigns']}>
    <BreadcrumbActionsProvider><Routes><Route element={<Shell />}>
      <Route path="/certification-campaigns" element={<Executions />} />
    </Route></Routes></BreadcrumbActionsProvider>
  </MemoryRouter></StrictMode>);
}

it('abre una ejecución en curso y conserva un único cierre y navegación al actualizar y finalizar', async () => {
  mount();
  expect(await screen.findByText('Capturando evidencia')).toBeTruthy();
  const header = screen.getByRole('navigation', { name: 'Acciones de la campaña' });
  expect(within(header).getAllByRole('button', { name: 'Cerrar detalle' })).toHaveLength(1);
  fireEvent.click(screen.getByRole('button', { name: 'Actualizar progreso' }));
  expect(screen.getByText('Capturando evidencia')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Finalizar ejecución' }));
  expect(await screen.findByText('Resultado de Cajeros')).toBeTruthy();
  expect(within(header).getAllByRole('button', { name: 'Verificar Cajeros' })).toHaveLength(1);
  expect(within(header).getAllByRole('button', { name: 'Cerrar detalle' })).toHaveLength(1);
  await act(async () => { fireEvent.click(within(header).getByRole('button', { name: 'Cerrar detalle' })); });
  expect(screen.queryByText('Resultado de Cajeros')).toBeNull();
});

it('cambia de ejecución y vuelve al listado desde el breadcrumb sin conservar acciones anteriores', async () => {
  mount();
  fireEvent.click(screen.getByRole('button', { name: 'Abrir segunda ejecución' }));
  expect(await screen.findByText('Resultado de Cajeros inverso')).toBeTruthy();
  const header = screen.getByRole('navigation', { name: 'Acciones de la campaña' });
  expect(within(header).getAllByRole('button', { name: 'Verificar Cajeros inverso' })).toHaveLength(1);
  expect(within(header).queryByRole('button', { name: /^Verificar Cajeros$/ })).toBeNull();
  await act(async () => { fireEvent.click(within(header).getByRole('button', { name: 'Volver a campañas' })); });
  expect(screen.queryByText('Resultado de Cajeros inverso')).toBeNull();
  expect(within(header).queryByRole('button', { name: 'Cerrar detalle' })).toBeNull();
});

it('abre y actualiza la ejecución dentro del layout real de SATAxis', async () => {
  render(<StrictMode><MemoryRouter initialEntries={['/certification-campaigns']}>
    <Routes><Route element={<MainLayout />}>
      <Route path="/certification-campaigns" element={<Executions />} />
    </Route></Routes>
  </MemoryRouter></StrictMode>);
  expect(await screen.findByText('Capturando evidencia')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Actualizar progreso' }));
  fireEvent.click(screen.getByRole('button', { name: 'Finalizar ejecución' }));
  expect(await screen.findByText('Resultado de Cajeros')).toBeTruthy();
});

it('abre el detalle real de certificación desde una selección por ID mientras sigue en curso', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const progress = { queueItemId: 'trabajo', status: 'Running', isTerminal: false, progressPercent: 80,
    progressCurrent: 80, progressTotal: 100, progressMessage: 'Capturando evidencia real', errorMessage: '', lastProgressAt: '2026-11-04T18:00:01Z' };
  vi.spyOn(certificationExecutionsApi, 'fetchRunProgress').mockResolvedValue({ run: runningRun, progress });
  vi.spyOn(certificationExecutionsApi, 'fetchExecutions').mockResolvedValue({
    items: [{ ...runningRun, progress }], page: 1, pageSize: 25, totalCount: 1, totalPages: 1,
    startedFrom: '', startedToExclusive: '', verifiedCount: 0, runningCount: 1, currentDeviationCount: 0,
    campaignsWithoutCurrentResultCount: 0, periodDeviationCount: 0, periodHighRiskDeviationCount: 0,
  });
  const finished = { ...runningRun, status: 'PendingVerification' as const, canVerify: true, finishedAt: '2026-11-04T18:01:00Z' };
  vi.spyOn(certificationExecutionsApi, 'fetchRunHeader').mockResolvedValue({
    run: finished, scopeSelectionSummary: null, campaignScope: null, evidenceSources: [], certificationEvidencePackage: null,
    findingSeverities: { critical: 0, high: 0, medium: 0, low: 0 },
    overview: {
      totalPeople: 0, certifiedPeople: 0, peopleWithFindings: 0, coverageIncompletePeople: 0,
      noApplicableAccessPeople: 0, completelyEvaluatedPeople: 0, totalAccesses: 0, evaluatedAccesses: 0,
      compliantAccesses: 0, accessFindings: 0, notEvaluableAccesses: 0, notApplicableAccesses: 0,
      missingAccesses: 0, excessAccesses: 0, forbiddenAccesses: 0, orphanAccesses: 0, unmappedAccesses: 0,
      nonAccessFindings: 0, completeEvidenceSources: 0, partialEvidenceSources: 0, unavailableEvidenceSources: 0,
      notApplicableEvidenceSources: 0, incidentCount: 0,
    },
  });
  const detailRead = vi.spyOn(certificationExecutionsApi, 'fetchRunDetail');
  vi.spyOn(dashboard, 'fetchWorkbenchDashboard').mockImplementation(() => new Promise(() => {}));
  try {
    render(<MemoryRouter initialEntries={['/certification-campaigns']}><QueryClientProvider client={client}><ExecutionQueueRealtimeProvider>
      <Routes><Route element={<MainLayout />}>
        <Route path="/certification-campaigns" element={<CertificationExecutionsPage initialRunId="primera" />} />
      </Route></Routes>
    </ExecutionQueueRealtimeProvider></QueryClientProvider></MemoryRouter>);
    expect((await screen.findAllByText('Capturando evidencia real')).length).toBeGreaterThan(0);
    expect(screen.queryByText('No se pudo mostrar esta pantalla')).toBeNull();
    await act(async () => {
      client.setQueryData(DOMAIN_QUERIES.certificationCampaignRuns.keys.progress('primera'), {
        run: finished, progress: { ...progress, status: 'Completed', isTerminal: true, progressPercent: 100 },
        events: [], eventDetails: [], campaignScope: null,
      });
    });
    expect(await screen.findByRole('heading', { name: 'Cajeros' })).toBeTruthy();
    expect(screen.getAllByRole('button', { name: 'Verificar ejecución' }).length).toBeGreaterThan(0);
    expect(detailRead).not.toHaveBeenCalled();
  } finally { cleanup(); client.clear(); }
});

it('navega desde otra ficha hacia la ruta lazy de campañas sin ciclo en el encabezado', async () => {
  let resolve!: (module: { default: typeof Executions }) => void;
  const LazyExecutions = lazy(() => new Promise<{ default: typeof Executions }>(done => { resolve = done; }));
  render(<MemoryRouter initialEntries={['/certification-process']}>
    <Routes><Route element={<MainLayout />}>
      <Route path="/certification-process" element={<><Link to="/certification-campaigns">Ver ejecuciones</Link><Executions /></>} />
      <Route path="/certification-campaigns" element={<Suspense fallback={<><BreadcrumbActionsPending /><p>Cargando pantalla</p></>}><LazyExecutions /></Suspense>} />
    </Route></Routes>
  </MemoryRouter>);
  expect(await screen.findByText('Capturando evidencia')).toBeTruthy();
  fireEvent.click(screen.getByRole('link', { name: 'Ver ejecuciones' }));
  expect(await screen.findByText('Cargando pantalla')).toBeTruthy();
  await act(async () => { resolve({ default: Executions }); });
  expect(await screen.findByText('Capturando evidencia')).toBeTruthy();
});

it('actualiza las acciones sin realimentar el layout que calcula la navegación', async () => {
  function ActionsPage() {
    const [count, setCount] = useState(0);
    const onBack = useCallback(() => {}, []);
    return <BreadcrumbActions title="Campaña ejecutada" onBack={onBack}>
      <button onClick={() => setCount(current => current + 1)}>Acción {count}</button>
    </BreadcrumbActions>;
  }
  render(<MemoryRouter initialEntries={['/certification-campaigns']}>
    <Routes><Route element={<MainLayout />}>
      <Route path="/certification-campaigns" element={<ActionsPage />} />
    </Route></Routes>
  </MemoryRouter>);
  await screen.findAllByRole('button', { name: 'Acción 0' });
  sidebarRender.mockClear();
  fireEvent.click(screen.getAllByRole('button', { name: 'Acción 0' })[0]);
  expect(await screen.findAllByRole('button', { name: 'Acción 1' })).toHaveLength(2);
  expect(sidebarRender).not.toHaveBeenCalled();
});

function Draft() {
  const [name, setName] = useState('Original');
  const [assigned, setAssigned] = useState(false);
  useUnsavedChangesGuard(name !== 'Original' || assigned, false);
  return <>
    <input aria-label="Nombre del borrador" value={name} onChange={event => setName(event.target.value)} />
    <label><input type="checkbox" checked={assigned} onChange={event => setAssigned(event.target.checked)} />Relación asignada</label>
  </>;
}

function Editor({ create }: { create: boolean }) {
  const manager = useModalManager<Execution>(create ? 'create' : 'edit', create ? null : first);
  return <>
    <SplitLayout<Execution> layoutMode="fullscreen" manager={manager} rows={[first]} columns={[]}
      getRowId={row => row.id} editSlot={() => <Draft />} createSlot={() => <Draft />} />
    <SataxisDialogHost />
  </>;
}

it.each([false, true])('protege el borrador al volver por breadcrumb y cerrar la ficha (alta: %s)', async create => {
  render(<MemoryRouter initialEntries={['/certification-campaigns']}>
    <BreadcrumbActionsProvider><Routes><Route element={<Shell />}>
      <Route path="/certification-campaigns" element={<Editor create={create} />} />
    </Route></Routes></BreadcrumbActionsProvider>
  </MemoryRouter>);
  // Una relación modificada basta: el texto sigue siendo el valor inicial.
  fireEvent.click(screen.getByRole('checkbox', { name: 'Relación asignada' }));
  fireEvent.click(screen.getByRole('button', { name: 'Volver a campañas' }));
  const dialog = await screen.findByRole('dialog');
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  await act(async () => { fireEvent.click(within(dialog).getByRole('button', { name: 'Seguir editando' })); });
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect((screen.getByRole('checkbox', { name: 'Relación asignada' }) as HTMLInputElement).checked).toBe(true);
  expect((screen.getByRole('textbox', { name: 'Nombre del borrador' }) as HTMLInputElement).value).toBe('Original');
  fireEvent.change(screen.getByRole('textbox', { name: 'Nombre del borrador' }), { target: { value: 'Conservar este valor' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  const discard = within(await screen.findByRole('dialog')).getByRole('button', { name: 'Descartar' });
  await act(async () => { fireEvent.click(discard); });
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Nombre del borrador' })).toBeNull());
});

it.each([false, true])('deja cerrar sin confirmación al restaurar los valores iniciales (alta: %s)', async create => {
  render(<MemoryRouter initialEntries={['/certification-campaigns']}>
    <BreadcrumbActionsProvider><Routes><Route element={<Shell />}>
      <Route path="/certification-campaigns" element={<Editor create={create} />} />
    </Route></Routes></BreadcrumbActionsProvider>
  </MemoryRouter>);
  const checkbox = screen.getByRole('checkbox', { name: 'Relación asignada' });
  fireEvent.click(checkbox);
  fireEvent.click(checkbox);
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: 'Volver a campañas' })); });
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(screen.queryByRole('textbox', { name: 'Nombre del borrador' })).toBeNull();
});
