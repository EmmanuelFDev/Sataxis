// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { useState } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { RememberedViewStateScope } from '@/shared/hooks/useRememberedViewState';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { ApiError } from '@/services/api';
import * as repository from '../api/scheduledJobsRepository';
import type { ScheduledJob } from '../domain/scheduledJob.types';
import type { ScheduledQueueItem } from '../domain/scheduledQueue.types';
import type { ScheduledProcessSelection } from '../hooks/useScheduledProcessesRouteSelection';
import { useScheduledQueueQuery } from '../hooks/useScheduledQueueQuery';
import { ScheduledQueueCatalog } from './ScheduledQueueCatalog';

vi.mock('@/features/auth/AuthContext', async importActual => ({
  ...await importActual<typeof import('@/features/auth/AuthContext')>(),
  useResourcePermission: (key: string) => ['ScheduledJob.Read', 'ScheduledJob.UpdateAttributes'].includes(key),
}));
const timeZone = vi.hoisted(() => ({ data: { ianaId: 'UTC', localNow: '2030-01-01T00:00:00' } }));
vi.mock('@/services/systemTimeZone', async importActual => ({
  ...await importActual<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => timeZone,
}));
vi.mock('../hooks/useScheduledJobReasonPolicies', () => ({ useScheduledJobReasonPolicies: () => () => null }));

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

const id = '11111111-1111-4111-8111-111111111111';
const row: ScheduledQueueItem = { id, name: 'Reporte de prueba', module: 'Report', scheduleType: 'Manual', isEnabled: true,
  nextRunAt: null, lastRunAt: null, lastResultMessage: 'Resultado completo', status: 'Idle', queueState: 'En espera',
  canCancel: false, canPause: true, canRunNow: true, source: 'ScheduledJob', deletionPending: false, governedOperations: [] };
const job: ScheduledJob = { id, code: 'REPORTE', name: row.name, jobType: 'Report', scheduleType: 'Manual', cronExpression: '',
  parametersJson: '{}', connectorId: null, connectorName: '', isEnabled: true, status: 'Idle', lastRunAt: null, nextRunAt: null,
  lastResultMessage: '', createdAt: '2026-11-28T00:00:00Z', updatedAt: null, deletedAt: null, isDeleted: false,
  deletionPending: false, deletionTaskId: null, governedOperations: [], pendingOperations: [], rowVersion: 'AQ==' };

it.each([false, true])('conserva el borrador fuera de página y tras refrescar, con recurso eliminado=%s', async deleted => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn((query: string) => ({ matches: false, media: query, onchange: null,
    addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}, dispatchEvent: () => false })));
  let selectedExists = true;
  const load = vi.spyOn(repository, 'fetchScheduledQueue').mockImplementation(async request => ({
    total: request.itemId ? (selectedExists ? 1 : 0) : 201, page: request.itemId ? 1 : request.page, pageSize: request.pageSize,
    items: request.itemId && selectedExists ? [row] : [], paused: false,
  }));
  vi.spyOn(repository, 'fetchScheduledQueueState').mockResolvedValue({ paused: false });
  let serverJob = job;
  vi.spyOn(repository, 'fetchScheduledJobById').mockImplementation(async () => {
    if (!selectedExists) throw new ApiError(404, 'El proceso ya no está disponible.');
    return serverJob;
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  function Harness() {
    const [selection, setSelection] = useState<Extract<ScheduledProcessSelection, { kind: 'queue' }> | null>(
      { kind: 'queue', id, mode: 'edit', surface: 'detail' });
    const query = useScheduledQueueQuery({ initialPageSize: 100 });
    return <><button onClick={() => query.changePage(2, 100)}>Cambiar página de prueba</button>
      <ScheduledQueueCatalog initialPageSize={100} selection={selection} onClearSelection={() => setSelection(null)}
        onSelectQueueItem={(nextId, mode = 'view', surface = 'detail') => setSelection({ kind: 'queue', id: nextId, mode, surface })} /></>;
  }
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><RememberedViewStateScope><Harness /><SataxisDialogHost /></RememberedViewStateScope></QueryClientProvider>
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/scheduled-processes'] });
  render(<RouterProvider router={router} />);
  const input = await screen.findByLabelText<HTMLInputElement>('Nombre', { exact: false });
  await waitFor(() => expect(input.disabled).toBe(false));
  fireEvent.change(input, { target: { value: 'Borrador conservado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cambiar página de prueba' }));
  await waitFor(() => expect(load).toHaveBeenCalledWith(
    expect.objectContaining({ page: 2, pageSize: 100 }),
    expect.any(AbortSignal),
  ));
  serverJob = { ...job, name: 'Versión nueva del servidor', rowVersion: 'Ag==' };
  selectedExists = !deleted;
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.scheduledJobs.keys.domain }); });
  await waitFor(() => expect(client.getQueryState([
    ...DOMAIN_QUERIES.scheduledJobs.keys.queue, 'item', id,
  ])?.status).toBe(deleted ? 'error' : 'success'));
  expect(screen.getByLabelText<HTMLInputElement>('Nombre', { exact: false }).value).toBe('Borrador conservado');
  fireEvent.click(screen.getByRole('button', { name: /^Cancelar$/ }));
  const continueEditing = await screen.findByRole('button', { name: 'Seguir editando' });
  await act(async () => { fireEvent.click(continueEditing); });
  expect(screen.getByLabelText<HTMLInputElement>('Nombre', { exact: false }).value).toBe('Borrador conservado');
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: /^Cancelar$/ })); });
  fireEvent.click(await screen.findByRole('button', { name: /^Descartar$/ }));
  await waitFor(() => expect(screen.queryByLabelText('Nombre', { exact: false })).toBeNull());
}, 15000);
