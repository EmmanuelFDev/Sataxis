// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Route, RouterProvider, Routes, useNavigate } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { workerOperationsApi } from '../../api/workerOperationsApi';
import type { ExecutionQueueItemDto } from '../../api/workerOperations.dto';
import { ApiError, type PagedResult } from '@/services/api';
import { WorkerQueueCatalog } from './WorkerQueueCatalog';

const item: ExecutionQueueItemDto = { id: '11111111-1111-4111-8111-111111111111', status: 'Completed', rowVersion: 'AQ==',
  queueName: 'iam-access', jobType: 'AccessRemediationExecution', operationType: 'Grant', operationVersion: 1,
  priority: 'Normal', priorityWeight: 0, payloadJson: '{}', requestSource: '', entityType: 'AccessRemediationTask',
  correlationId: '', availableAt: '2026-10-31T12:00:00Z', lockedByWorkerName: '', attempts: 1, maxAttempts: 3,
  progressPercent: 100, progressCurrent: 1, progressTotal: 1, progressMessage: '', waitingForResource: '', waitingReasonCode: '',
  pauseRequested: false, pauseReason: '', cancelRequested: false, cancelReason: '', resultJson: '{}', errorMessage: '' };
const first: PagedResult<ExecutionQueueItemDto> = { items: [item], total: 41, page: 1, pageSize: 20 };

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function PersonResourceDetail() {
  const navigate = useNavigate();
  return <><p>Ficha de Ana Vega</p><button onClick={() => navigate(-1)}>Atrás a Worker</button></>;
}

function setup(row: ExecutionQueueItemDto = item, withResourceRoute = false) {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({ matches: false, media: query, onchange: null,
    addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}, dispatchEvent: () => false })));
  vi.spyOn(workerOperationsApi, 'getSettings').mockImplementation(() => new Promise(() => {}));
  let resolve: (value: PagedResult<ExecutionQueueItemDto>) => void = () => {};
  let reject: (error: Error) => void = () => {};
  const response = new Promise<PagedResult<ExecutionQueueItemDto>>((done, fail) => { resolve = done; reject = fail; });
  const load = vi.spyOn(workerOperationsApi, 'listQueue').mockResolvedValueOnce({ ...first, items: [row] }).mockReturnValueOnce(response);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}>{withResourceRoute ? <Routes>
      <Route path="/worker-operations" element={<WorkerQueueCatalog />} />
      <Route path="/persons" element={<PersonResourceDetail />} />
    </Routes> : <WorkerQueueCatalog />}</QueryClientProvider>
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/worker-operations'] });
  render(<RouterProvider router={router} />);
  return { client, load, resolve, reject, router };
}

it.each([['Recurso', 0], ['Entidad principal', 1], ['Entidad de dominio', 2]] as const)(
  'el enlace de %s vuelve al detalle real de Worker con Atrás y conserva Adelante', async (_label, index) => {
    const personId = '22222222-2222-4222-8222-222222222222';
    const row: ExecutionQueueItemDto = {...item, entityType:'Person', changeContext: {
      operation:'Modificar Identidad',resource:'Ana Vega',resourceType:'Identidad',
      primaryResource:{kind:'person',id:personId,label:'Identidad',parentId:null},
      requestedBy:'',requestReason:'',observations:'',changes:[],
    }};
    vi.spyOn(workerOperationsApi, 'getItem').mockResolvedValue(row);
    const test = setup(row, true);
    await screen.findByText('41 resultados');
    fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
    const dialog = await screen.findByRole('dialog');
    const links = await within(dialog).findAllByRole('link',{name:'Identidad: Ana Vega'});
    expect(links).toHaveLength(3);
    const origin = test.router.state.location;
    fireEvent.click(links[index]);
    await screen.findByText('Ficha de Ana Vega');
    expect(test.router.state.location.state).toEqual({personId,mode:'view'});
    test.resolve({...first,items:[row]});
    await act(async () => { await test.router.navigate(-1); });
    const restored = await screen.findByRole('dialog');
    expect(restored.textContent).toContain(item.id);
    expect(await within(restored).findAllByRole('link',{name:'Identidad: Ana Vega'})).toHaveLength(3);
    expect(test.router.state.location.state).toEqual(origin.state);
    await act(async () => { await test.router.navigate(1); });
    await screen.findByText('Ficha de Ana Vega');
  });

it('mantiene filas, total y paginación durante una actualización automática', async () => {
  const test = setup(); await screen.findByText('41 resultados');
  let refresh!: Promise<void>;
  act(() => { refresh = test.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.table }); });
  await waitFor(() => expect(test.load).toHaveBeenCalledTimes(2));
  expect(screen.getByTitle(`ID público: ${item.id}`)).toBeTruthy();
  expect(screen.getByText('41 resultados')).toBeTruthy();
  expect((screen.getByRole('button', { name: 'Ir a la página siguiente' }) as HTMLButtonElement).disabled).toBe(false);
  await act(async () => { test.resolve({ ...first, items: [{ ...item, progressPercent: 50, status: 'Running' }], total: 42 }); await refresh; });
  expect(await screen.findByText('42 resultados')).toBeTruthy();
  expect(screen.getByTitle(`ID público: ${item.id}`)).toBeTruthy();
});

it('permite cerrar y reabrir el mismo trabajo desde la tabla', async () => {
  let finishSecond!: (value: ExecutionQueueItemDto) => void;
  const secondRead = new Promise<ExecutionQueueItemDto>(resolve => { finishSecond = resolve; });
  const loadDetail = vi.spyOn(workerOperationsApi, 'getItem')
    .mockResolvedValueOnce(item).mockReturnValueOnce(secondRead);
  const test = setup();
  await screen.findByText('41 resultados');
  fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
  const dialog = await screen.findByRole('dialog');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
  await waitFor(() => expect(test.router.state.location.state).toMatchObject({ itemId: item.id }));
  await waitFor(() => expect(test.router.state.location.state).toMatchObject({ __entityDetailHistoryScope: 'worker:queue-item' }));
  await waitFor(() => expect(loadDetail).toHaveBeenCalledTimes(2));
  expect(screen.queryByRole('dialog')).toBeNull();
  await act(async () => finishSecond({ ...item, progressPercent: 75 }));
  await screen.findByRole('dialog');
});

it('conserva el menú del detalle ante un error temporal posterior a la primera carga', async () => {
  const allowed = { allowed: true, blockReason: '', visible: true };
  const denied = { allowed: false, blockReason: '', visible: false };
  const active = { ...item, status: 'Running', progressPercent: 20, actionCapabilities: {
    canPause: allowed, canCancel: allowed, canResume: denied, canRetry: denied, canObserve: denied,
  } };
  let finish!: (value: ExecutionQueueItemDto) => void;
  const initialLoad = new Promise<ExecutionQueueItemDto>(resolve => { finish = resolve; });
  const loadDetail = vi.spyOn(workerOperationsApi, 'getItem').mockReturnValueOnce(initialLoad);
  const test = setup(active); await screen.findByText('41 resultados');
  fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
  await waitFor(() => expect(loadDetail).toHaveBeenCalledTimes(1));
  await act(async () => finish(active));
  const dialog = await screen.findByRole('dialog');
  await userEvent.setup().click(within(dialog).getByRole('button', { name: 'Acciones' }));
  expect(await screen.findByText('Pausar', { exact: true })).toBeTruthy();
  loadDetail.mockRejectedValueOnce(new Error('Consulta temporalmente no disponible'));
  await act(async () => { await test.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(item.id) }); });
  expect((await screen.findByRole('alert', { hidden: true })).textContent).toContain('No se pudo actualizar');
  expect(screen.getByRole('dialog', { hidden: true })).toBe(dialog);
  expect(screen.getByText('Pausar', { exact: true })).toBeTruthy();
  await userEvent.setup().keyboard('{Escape}');
  loadDetail.mockResolvedValueOnce({ ...active, progressPercent: 70 });
  await act(async () => {
    await test.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(item.id) });
  });
  await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
  expect(screen.getByRole('dialog')).toBe(dialog);
});

it('permite recuperar una carga inicial fallida sin perder la selección', async () => {
  const loadDetail = vi.spyOn(workerOperationsApi, 'getItem').mockRejectedValueOnce(new ApiError(500, 'Fallo temporal'));
  const test = setup(); await screen.findByText('41 resultados');
  fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
  await screen.findByRole('alert');
  const selectedLocation = test.router.state.location;
  loadDetail.mockResolvedValueOnce(item);
  fireEvent.click(screen.getByRole('button', { name: 'Reintentar carga del detalle' }));
  await screen.findByRole('dialog');
  expect(test.router.state.location).toEqual(selectedLocation);
  expect(screen.queryByRole('alert')).toBeNull();
});

it.each([401, 403, 404])('retira la ficha si el servidor confirma acceso perdido o inexistencia (%s)', async status => {
  const loadDetail = vi.spyOn(workerOperationsApi, 'getItem').mockResolvedValueOnce(item);
  const test = setup(); await screen.findByText('41 resultados');
  fireEvent.click(screen.getByTitle(`ID público: ${item.id}`));
  const dialog = await screen.findByRole('dialog');
  loadDetail.mockRejectedValueOnce(new ApiError(status, 'No disponible'));
  await act(async () => { await test.client.invalidateQueries({ queryKey: DOMAIN_QUERIES.executionQueue.keys.item(item.id) }); });
  await waitFor(() => expect(dialog.isConnected).toBe(false));
});

it('no vacía la tabla al pulsar Actualizar ni si falla la consulta', async () => {
  const test = setup(); await screen.findByText('41 resultados');
  fireEvent.click(screen.getByRole('button', { name: 'Actualizar' }));
  await waitFor(() => expect(test.load).toHaveBeenCalledTimes(2));
  expect(screen.getByTitle(`ID público: ${item.id}`)).toBeTruthy();
  expect(screen.getByText('41 resultados')).toBeTruthy();
  await act(async () => test.reject(new Error('Fallo temporal de consulta')));
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'No se pudo actualizar la lista. Se conservan los últimos datos disponibles.');
  expect(screen.getByTitle(`ID público: ${item.id}`)).toBeTruthy();
  expect(screen.getByText('41 resultados')).toBeTruthy();
});
