// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useIsFetching } from '@tanstack/react-query';
import { createBrowserRouter, MemoryRouter, RouterProvider, useParams } from 'react-router-dom';
import type { ReactNode } from 'react';
import { useState } from 'react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { accessChangeTasksApi } from '../../api/accessChangeTasksApi';
import { accessRemediationTasksApi } from '../../api/accessRemediationTasksApi';
import { useAccessChangeTaskDetailQuery } from '../../hooks/useAccessChangeTaskDetailQuery';
import { useAccessRemediationTaskDetailQuery } from '../../hooks/useAccessRemediationTaskDetailQuery';
import { AccessChangeTaskDetailView } from './model/AccessChangeTaskDetail';
import { AccessRemediationTaskDetailView } from './remediation/AccessRemediationTaskDetail';
import { AccessDeviationDetailView } from '@/features/access-deviations/components/AccessDeviationDetailContainer';
import { useAccessDeviationQuery } from '@/features/access-deviations/hooks/useAccessDeviationQuery';
import * as deviations from '@/features/access-deviations/api/accessDeviationsRepository';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { BreadcrumbActionsProvider, useBreadcrumbActions } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { mapAccessDeviation } from '@/features/access-deviations/domain/accessDeviationMapper';
import type { AccessDeviation } from '@/features/access-deviations/domain/accessDeviationTypes';
import { BrowserHistoryDirectionProvider } from '@/shared/hooks/BrowserHistoryDirectionProvider';
import { WorkerOperationDetail } from '@/features/worker-operations/components/detail/WorkerOperationDetail';
import type { WorkerQueueItem } from '@/features/worker-operations/domain/workerOperation.types';
import { mapAccessChangeTask } from '../../domain/accessChangeTask.mapper';
import { mapAccessRemediationTask } from '../../domain/accessRemediationTask.mapper';
import { AccessChangeTasksCatalog } from '../model/AccessChangeTasksCatalog';
import { AccessRemediationTasksCatalog } from '../remediation/AccessRemediationTasksCatalog';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }) }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, operationReasonMode: 'Optional' }),
}));
const id = '11111111-1111-4111-8111-111111111111';
beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function Model({ open, taskId = id }: { open: boolean; taskId?: string }) {
  const query = useAccessChangeTaskDetailQuery(open ? taskId : null);
  return query.data ? <><span>Lectura compartida</span><AccessChangeTaskDetailView taskId={taskId} query={query} onClose={() => {}} /></> : null;
}
function Remediation({ open, taskId = id }: { open: boolean; taskId?: string }) {
  const query = useAccessRemediationTaskDetailQuery(open ? taskId : null);
  return query.data ? <><span>Lectura compartida</span><AccessRemediationTaskDetailView taskId={taskId} query={query} onClose={() => {}} /></> : null;
}
function Deviation({ open }: { open: boolean }) {
  const query = useAccessDeviationQuery(open ? id : null);
  return query.data ? <><span>Lectura compartida</span><AccessDeviationDetailView deviationId={id} query={query} onClose={() => {}} /></> : null;
}

it.each(['modelo', 'acceso'] as const)('%s no sustituye una lectura inicial pendiente o fallida por la fila anterior', async kind => {
  const dto = { id, status: 'Cancelled', entityType: 'Person' };
  let rejectRead!: (error: Error) => void;
  const pending = new Promise<typeof dto>((_resolve, reject) => { rejectRead = reject; });
  const read = kind === 'modelo'
    ? vi.spyOn(accessChangeTasksApi, 'getById').mockReturnValueOnce(pending).mockResolvedValue(dto)
    : vi.spyOn(accessRemediationTasksApi, 'getById').mockReturnValueOnce(pending).mockResolvedValue(dto);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Surface() {
    const model = useAccessChangeTaskDetailQuery(kind === 'modelo' ? id : null);
    const access = useAccessRemediationTaskDetailQuery(kind === 'acceso' ? id : null);
    return kind === 'modelo'
      ? <AccessChangeTaskDetailView taskId={id} initialTask={mapAccessChangeTask(dto)} query={model} onClose={() => {}} />
      : <AccessRemediationTaskDetailView taskId={id} initialTask={mapAccessRemediationTask(dto)} query={access} onClose={() => {}} />;
  }
  const view = render(<MemoryRouter><QueryClientProvider client={client}><Surface /></QueryClientProvider></MemoryRouter>);
  try {
    expect(screen.getByText(/Cargando detalle/)).toBeTruthy();
    expect(screen.queryByRole('tab', { name: 'Resumen' })).toBeNull();
    await act(async () => rejectRead(new Error('Lectura de prueba rechazada')));
    expect(await screen.findByText(/No se pudo cargar el detalle/)).toBeTruthy();
    expect(screen.queryByRole('tab', { name: 'Resumen' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    await screen.findByRole('tab', { name: 'Resumen' });
    expect(read).toHaveBeenCalledTimes(2);
  } finally { view.unmount(); client.clear(); }
});

it.each(['modelo', 'acceso'] as const)('%s conserva el detalle confirmado y su pestaña durante un refresco demorado y fallido', async kind => {
  const dto = { id, status: 'Cancelled', entityType: 'Person' };
  let rejectRead!: (error: Error) => void;
  const pending = new Promise<typeof dto>((_resolve, reject) => { rejectRead = reject; });
  const read = kind === 'modelo'
    ? vi.spyOn(accessChangeTasksApi, 'getById').mockResolvedValueOnce(dto).mockReturnValueOnce(pending)
    : vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValueOnce(dto).mockReturnValueOnce(pending);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const Surface = kind === 'modelo' ? Model : Remediation;
  const domain = kind === 'modelo' ? DOMAIN_QUERIES.accessChangeTasks : DOMAIN_QUERIES.accessRemediationTasks;
  const view = render(<MemoryRouter><QueryClientProvider client={client}><Surface open /></QueryClientProvider></MemoryRouter>);
  try {
    fireEvent.click(await screen.findByRole('tab', { name: 'Solicitud y resultado' }));
    let refreshed!: Promise<void>;
    act(() => { refreshed = client.invalidateQueries({ queryKey: domain.keys.item(id) }); });
    await waitFor(() => expect(read).toHaveBeenCalledTimes(2));
    expect(screen.getByRole('tab', { name: 'Solicitud y resultado' }).getAttribute('aria-selected')).toBe('true');
    expect(screen.queryByText(/Cargando detalle/)).toBeNull();
    await act(async () => { rejectRead(new Error('Refresco de prueba rechazado')); await refreshed; });
    expect(screen.getByRole('tab', { name: 'Solicitud y resultado' }).getAttribute('aria-selected')).toBe('true');
    expect(screen.queryByText(/No se pudo cargar el detalle/)).toBeNull();
  } finally { view.unmount(); client.clear(); }
});

it.each(['modelo', 'acceso'] as const)('el catálogo de %s conserva la selección si falla el refresco de su ficha abierta', async kind => {
  const dto = { id, status: 'Cancelled', entityType: 'Person' };
  let rejectRead!: (error: Error) => void;
  const pending = new Promise<typeof dto>((_resolve, reject) => { rejectRead = reject; });
  vi.spyOn(accessChangeTasksApi, 'list').mockResolvedValue({ items: [], total: 0 });
  vi.spyOn(accessRemediationTasksApi, 'list').mockResolvedValue({ items: [], total: 0 });
  const read = kind === 'modelo'
    ? vi.spyOn(accessChangeTasksApi, 'getById').mockResolvedValueOnce(dto).mockReturnValue(pending)
    : vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValueOnce(dto).mockReturnValue(pending);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const selection = vi.fn();
  const domain = kind === 'modelo' ? DOMAIN_QUERIES.accessChangeTasks : DOMAIN_QUERIES.accessRemediationTasks;
  const Catalog = kind === 'modelo' ? AccessChangeTasksCatalog : AccessRemediationTasksCatalog;
  function Page() {
    const [selected, setSelected] = useState<string | null>(id);
    const fetching = useIsFetching({ queryKey: domain.keys.item(id) });
    return <><span>{fetching ? 'Leyendo ficha' : 'Lectura detenida'}</span>
      <Catalog selectedTaskId={selected} onSelectTask={next => { selection(next); setSelected(next); }} /></>;
  }
  const view = render(<MemoryRouter><QueryClientProvider client={client}>
    <Page />
  </QueryClientProvider></MemoryRouter>);
  try {
    fireEvent.click(await screen.findByRole('tab', { name: 'Solicitud y resultado' }));
    selection.mockClear();
    let refreshed!: Promise<void>;
    act(() => { refreshed = client.invalidateQueries({ queryKey: domain.keys.item(id) }); });
    await screen.findByText('Leyendo ficha');
    await act(async () => { rejectRead(new Error('Refresco de prueba rechazado')); await refreshed; });
    await screen.findByText('Lectura detenida');
    expect(read).toHaveBeenCalledTimes(2);
    expect(selection).not.toHaveBeenCalledWith(null);
    expect(screen.getByRole('tab', { name: 'Solicitud y resultado' }).getAttribute('aria-selected')).toBe('true');
  } finally { view.unmount(); client.clear(); }
});

it.each(['modelo', 'acceso'] as const)('el catálogo de %s muestra el error inicial en la ficha y permite reintentar sin perder la selección', async kind => {
  const dto = { id, status: 'Cancelled', entityType: 'Person' };
  let rejectRead!: (error: Error) => void;
  const pending = new Promise<typeof dto>((_resolve, reject) => { rejectRead = reject; });
  vi.spyOn(accessChangeTasksApi, 'list').mockResolvedValue({ items: [], total: 0 });
  vi.spyOn(accessRemediationTasksApi, 'list').mockResolvedValue({ items: [], total: 0 });
  const read = kind === 'modelo'
    ? vi.spyOn(accessChangeTasksApi, 'getById').mockReturnValueOnce(pending).mockResolvedValue(dto)
    : vi.spyOn(accessRemediationTasksApi, 'getById').mockReturnValueOnce(pending).mockResolvedValue(dto);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const selection = vi.fn();
  const Catalog = kind === 'modelo' ? AccessChangeTasksCatalog : AccessRemediationTasksCatalog;
  function Page() {
    const [selected, setSelected] = useState<string | null>(id);
    return <Catalog selectedTaskId={selected} onSelectTask={next => { selection(next); setSelected(next); }} />;
  }
  const view = render(<MemoryRouter><QueryClientProvider client={client}><Page /></QueryClientProvider></MemoryRouter>);
  try {
    expect(await screen.findByText(/Cargando detalle/)).toBeTruthy();
    await act(async () => rejectRead(new Error('Lectura inicial de prueba rechazada')));
    expect(await screen.findByText(/No se pudo cargar el detalle/)).toBeTruthy();
    expect(selection).not.toHaveBeenCalledWith(null);
    fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    await screen.findByRole('tab', { name: 'Resumen' });
    expect(read).toHaveBeenCalledTimes(2);
  } finally { view.unmount(); client.clear(); }
});

it.each(['modelo', 'acceso', 'desvío'] as const)('%s monta el detalle con la consulta ya resuelta, conserva invalidación y relee al reabrir', async kind => {
  const read = kind === 'modelo' ? vi.spyOn(accessChangeTasksApi, 'getById').mockResolvedValue({ id, status: 'Completed', jobType: 'FormalOrganizationLifecycle', entityType: 'Person' })
    : kind === 'acceso' ? vi.spyOn(accessRemediationTasksApi, 'getById').mockResolvedValue({ id, status: 'Cancelled' })
      : vi.spyOn(deviations, 'getAccessDeviation').mockResolvedValue({ id, deviationNumber: 'QA', status: 'Open', severity: 'Low' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const Surface = kind === 'modelo' ? Model : kind === 'acceso' ? Remediation : Deviation;
  const wrapper = ({ children }: { children: ReactNode }) => <MemoryRouter><QueryClientProvider client={client}>{children}</QueryClientProvider></MemoryRouter>;
  const view = render(<Surface open />, { wrapper });
  await screen.findByText('Lectura compartida');
  expect(read).toHaveBeenCalledTimes(1);
  const domain = kind === 'modelo' ? DOMAIN_QUERIES.accessChangeTasks : kind === 'acceso' ? DOMAIN_QUERIES.accessRemediationTasks : DOMAIN_QUERIES.accessDeviations;
  await act(async () => client.invalidateQueries({ queryKey: domain.keys.item(id) }));
  expect(read).toHaveBeenCalledTimes(2);
  view.rerender(<Surface open={false} />);
  view.rerender(<Surface open />);
  await screen.findByText('Lectura compartida');
  expect(read).toHaveBeenCalledTimes(3);
  await waitFor(() => expect(client.isFetching()).toBe(0));
  view.unmount(); client.clear();
});

it('el detalle operativo identifica el caso aunque la selección conserve el número de otra detección', async () => {
  const dto = { id, caseId: id, caseNumber: 'CASO-QA-001', deviationNumber: 'DETECCION-QA-002', status: 'InReview', severity: 'Low' };
  const initial = mapAccessDeviation(dto);
  const read = vi.spyOn(deviations, 'getAccessDeviation').mockResolvedValue(dto);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Header() {
    const breadcrumb = useBreadcrumbActions();
    return <nav aria-label="Título del caso">{breadcrumb?.title}</nav>;
  }
  function Page() {
    const manager = useModalManager<AccessDeviation>('view', initial);
    const query = useAccessDeviationQuery(id);
    return <SplitLayout<AccessDeviation> layoutMode="drawer" manager={manager} rows={[initial]} columns={[]}
      getRowId={row => row.key} getItemTitle={row => row.deviationNumber} total={1}
      editSlot={() => <AccessDeviationDetailView deviationId={id} query={query} initialDeviation={initial} />} />;
  }
  const view = render(<MemoryRouter><QueryClientProvider client={client}><BreadcrumbActionsProvider>
    <Header /><Page />
  </BreadcrumbActionsProvider></QueryClientProvider></MemoryRouter>);
  const header = within(screen.getByRole('navigation', { name: 'Título del caso' }));
  await header.findByText('CASO-QA-001');
  await waitFor(() => expect(client.isFetching()).toBe(0));
  expect(header.queryByText('DETECCION-QA-002')).toBeNull();
  expect(read).toHaveBeenCalledTimes(1);
  view.unmount(); client.clear();
});

it.each(['modelo', 'acceso', 'worker'] as const)('%s abre Resumen y sólo restaura la pestaña con Atrás', async kind => {
  const otherId = '22222222-2222-4222-8222-222222222222';
  vi.spyOn(accessChangeTasksApi, 'getById').mockImplementation(async id => ({
    id, status: 'Completed', jobType: 'FormalOrganizationLifecycle', entityType: 'Person',
  }));
  vi.spyOn(accessRemediationTasksApi, 'getById').mockImplementation(async id => ({ id, status: 'Cancelled' }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  function Detail() {
    const { taskId = id } = useParams();
    if (kind === 'modelo') return <Model open taskId={taskId} />;
    if (kind === 'acceso') return <Remediation open taskId={taskId} />;
    const item: WorkerQueueItem = {
      id: taskId, queueName: '', jobType: 'FormalOrganizationLifecycle', operationType: 'UpdateAttributes',
      operationVersion: 1, status: 'Completed', priority: 'Normal', priorityWeight: 1, payloadJson: '{}',
      requestSource: '', entityType: 'Person', correlationId: '', availableAt: '2026-11-11T00:00:00Z',
      lockedByWorkerName: '', attempts: 1, maxAttempts: 3, progressPercent: 100, progressCurrent: 1,
      progressTotal: 1, progressMessage: '', waitingForResource: '', waitingReasonCode: '',
      pauseRequested: false, pauseReason: '', cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: '',
    };
    return <WorkerOperationDetail item={item} onBack={() => void router.navigate(-1)} onClose={() => {}} />;
  }
  window.history.replaceState(null, '', `/task/${id}`);
  const router = createBrowserRouter([{ path: '/task/:taskId', element:
    <BrowserHistoryDirectionProvider><Detail /></BrowserHistoryDirectionProvider>,
  }]);
  const view = render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const expectTab = async (name: string) => {
    await waitFor(() => expect(screen.getByRole('tab', { name }).getAttribute('aria-selected')).toBe('true'));
  };
  try {
    await expectTab('Resumen');
    fireEvent.click(screen.getByRole('tab', { name: 'Solicitud y resultado' }));
    await expectTab('Solicitud y resultado');
    await act(async () => { await router.navigate(`/task/${otherId}`); });
    await expectTab('Resumen');
    fireEvent.click(screen.getByRole('tab', { name: 'Solicitud y resultado' }));
    await expectTab('Solicitud y resultado');
    await act(async () => { await router.navigate(-1); });
    await waitFor(() => expect(router.state.location.pathname).toBe(`/task/${id}`));
    await expectTab('Solicitud y resultado');
    await act(async () => { await router.navigate(1); });
    await waitFor(() => expect(router.state.location.pathname).toBe(`/task/${otherId}`));
    await expectTab('Resumen');
  } finally {
    view.unmount(); router.dispose(); client.clear();
  }
});
