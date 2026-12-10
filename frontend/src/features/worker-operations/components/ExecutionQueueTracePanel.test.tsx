// @vitest-environment jsdom
import { cleanup, fireEvent, render, renderHook, screen, waitFor, act } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import type { PropsWithChildren } from 'react';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { workerOperationsApi } from '../api/workerOperationsApi';
import type { ExecutionQueueTracePage, ExecutionQueueTraceItem } from '../executionQueueTraceTypes';
import { useTraceJobSelection } from '../hooks/useTraceJobSelection';
import { TraceJobActionDialog } from './TraceJobActionDialog';
vi.mock('@/features/access-approval-policy/hooks/useGeneralOperationReasonMode', () => ({
  useGeneralOperationReasonMode: () => ({ mode: 'Optional', isReady: true }),
}));
import { ExecutionQueueTracePanel } from './ExecutionQueueTracePanel';

const root = '11111111-1111-4111-8111-111111111111';
const allowed = { allowed: true, visible: true, blockReason: '' };
const denied = { allowed: false, visible: false, blockReason: 'No permitido' };
const jobs: ExecutionQueueTraceItem[] = Array.from({ length: 160 }, (_, index) => ({
  id: `22222222-2222-4222-8222-${String(index).padStart(12, '0')}`, kind: 'job', label: `Trabajo ${index}`,
  type: 'Trabajo de prueba', status: index < 50 ? 'Failed' : 'Completed', relationship: 'Trabajo derivado',
  actionCapabilities: { canPause: denied, canResume: denied, canRetry: index < 50 ? allowed : denied,
    canCancel: index < 50 ? allowed : denied, canObserve: denied },
}));

function page(section = 'jobs', current = 1, size = 20, status = '', search = '', directChildrenOnly = false): ExecutionQueueTracePage {
  const scope = directChildrenOnly ? jobs.slice(0, 3) : jobs;
  const rows = section === 'jobs' ? scope.filter(row => (!status || row.status === status) && (!search || row.label.includes(search))) : [];
  return { queueItemId: root, parentQueueItemId: null, queueStatus: 'Completed', section: section as ExecutionQueueTracePage['section'],
    availableStatuses: ['Failed', 'Completed'],
    summary: { hasRecordedAssociations: true, persons: 0, taskCount: 0, jobCount: 160, originCount: 0,
      accessTaskStatuses: {}, identityTaskStatuses: {}, otherTaskStatuses: {}, jobStatuses: { Failed: 50, Completed: 110 } },
    relations: { items: rows.slice((current - 1) * size, current * size), total: rows.length, page: current, pageSize: size } };
}

function wrapper({ children }: PropsWithChildren) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false } } });
  return <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}

function renderProtected(element: React.ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 }, mutations: { retry: false } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><SataxisDialogHost />{element}</QueryClientProvider>
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  return router;
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('extiende la tabla hasta el pie y mantiene el paginador al fondo en todas las vistas', async () => {
  vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (!String(path).includes('/trace?')) return { ianaId: 'America/Buenos_Aires' } as never;
    const params = new URL(String(path), 'http://localhost').searchParams;
    const section = params.get('section') ?? 'tasks';
    const response = page(section, 1, 20);
    response.summary.taskCount = 1;
    response.summary.originCount = 1;
    response.relations.items = [{ ...jobs[0], kind: section === 'jobs' ? 'job' : section === 'origins' ? 'origin' : 'task' }];
    response.relations.total = 1;
    return response as never;
  });

  renderProtected(<ExecutionQueueTracePanel id={root} />);
  const user = userEvent.setup();

  for (const tabName of ['Operaciones (1)', 'Trabajos (160)', 'Cambios asociados (1)']) {
    await user.click(await screen.findByRole('tab', { name: tabName }));
    const tableRegion = await screen.findByLabelText('Relaciones de trazabilidad');
    expect(tableRegion.className).toContain('flex-1');
    const paginator = screen.getByLabelText('Paginación de trazabilidad');
    expect(paginator.className).toContain('mt-auto');
  }
});

it('refleja la selección por grupo y deshabilita grupos sin trabajos elegibles', async () => {
  vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (!String(path).includes('/trace?')) return { ianaId: 'America/Buenos_Aires' } as never;
    const params = new URL(String(path), 'http://localhost').searchParams;
    const section = params.get('section') ?? 'tasks';
    const response = page(section, 1, 20);
    if (section === 'jobs') {
      response.relations.items = [jobs[0], jobs[50], { ...jobs[1], isHistoricalFailure: true }];
      response.relations.total = 3;
      response.summary.jobCount = 3;
      response.summary.jobStatuses = { Failed: 1, Completed: 1, HistoricalFailure: 1 };
    }
    return response as never;
  });

  renderProtected(<ExecutionQueueTracePanel id={root} />);
  const user = userEvent.setup();
  await user.click(await screen.findByRole('tab', { name: 'Trabajos (160)' }));

  const failedGroup = await screen.findByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' });
  const completedGroup = screen.getByRole('checkbox', { name: 'Seleccionar grupo Completados' });
  const historicalGroup = screen.getByRole('checkbox', { name: 'Seleccionar grupo Errores históricos' });
  expect(failedGroup.getAttribute('aria-checked')).toBe('false');
  expect(completedGroup.getAttribute('aria-checked')).toBe('false');
  expect(completedGroup.hasAttribute('data-disabled') || completedGroup.getAttribute('aria-disabled') === 'true').toBe(true);
  expect(historicalGroup.hasAttribute('data-disabled') || historicalGroup.getAttribute('aria-disabled') === 'true').toBe(true);

  await user.click(failedGroup);
  expect(failedGroup.getAttribute('aria-checked')).toBe('true');
  expect(completedGroup.getAttribute('aria-checked')).toBe('false');
  expect(screen.getByRole('button', { name: 'Acciones (1)' })).toBeTruthy();
});

it('filtra en servidor y reintenta cincuenta resultados entre páginas con un motivo corto', async () => {
  const requests: URLSearchParams[] = [];
  vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (!String(path).includes('/trace?')) return { ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' } as never;
    const params = new URL(String(path), 'http://localhost').searchParams;
    requests.push(params);
    return page(params.get('section') ?? 'tasks', Number(params.get('page') ?? 1), Number(params.get('pageSize') ?? 20), params.get('status') ?? '', params.get('search') ?? '') as never;
  });
  const retry = vi.spyOn(workerOperationsApi, 'executeBulkAction').mockResolvedValue({ affectedCount: 50, items: [] });
  renderProtected(<ExecutionQueueTracePanel id={root} />);
  const user = userEvent.setup();
  await user.click(await screen.findByRole('tab', { name: 'Trabajos (160)' }));
  await user.click(await screen.findByRole('button', { name: /Filtros avanzados/ }));
  const stateFilter = await screen.findByRole('menuitem', { name: 'Estado' });
  await user.click(stateFilter);
  fireEvent.click(await screen.findByRole('menuitemradio', { name: 'Fallido' }));
  await waitFor(() => expect(requests.at(-1)?.get('status')).toBe('Failed'));
  fireEvent.change(screen.getByRole('textbox', { name: 'Buscar por nombre, ID u operación…' }), { target: { value: 'Trabajo' } });
  await waitFor(() => expect(requests.at(-1)?.get('search')).toBe('Trabajo'));
  await user.click(screen.getAllByRole('checkbox', { name: 'Seleccionar fila' })[0]);
  expect(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }).getAttribute('aria-checked')).toBe('mixed');
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  expect(screen.getByRole('button', { name: 'Acciones (20)' })).toBeTruthy();
  await user.click(screen.getByRole('button', { name: 'Ir a la página siguiente' }));
  await screen.findByText('Trabajo 20');
  await waitFor(() => expect(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }).getAttribute('aria-checked')).toBe('false'));
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  expect(screen.getByRole('button', { name: 'Acciones (40)' })).toBeTruthy();
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  expect(screen.getByRole('button', { name: 'Acciones (20)' })).toBeTruthy();
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  await user.click(screen.getByRole('button', { name: 'Ir a la página siguiente' }));
  await screen.findByText('Trabajo 40');
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  await user.click(await screen.findByRole('button', { name: 'Acciones (50)' }));
  await user.click(await screen.findByRole('menuitem', { name: 'Reintentar' }));
  expect(screen.queryByRole('menu')).toBeNull();
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'R' } });
  await user.click(screen.getByRole('button', { name: 'Reintentar' }));
  await waitFor(() => expect(retry).toHaveBeenCalledWith(jobs.slice(0, 50).map(row => row.id), 'retry', 'R'));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(requests.some(params => params.get('page') === '3' && params.get('status') === 'Failed')).toBe(true);
}, 15_000);

it('abre con todos los trabajos y aplica hijos directos también a la selección completa', async () => {
  const requests: URLSearchParams[] = [];
  vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (!String(path).includes('/trace?')) return { ianaId: 'America/Buenos_Aires' } as never;
    const params = new URL(String(path), 'http://localhost').searchParams;
    requests.push(params);
    return page(params.get('section') ?? 'tasks', 1, Number(params.get('pageSize') ?? 20),
      '', '', params.get('directChildrenOnly') === 'true') as never;
  });
  renderProtected(<ExecutionQueueTracePanel id={root} />);
  const user = userEvent.setup();
  await user.click(await screen.findByRole('tab', { name: 'Trabajos (160)' }));
  await screen.findByText('Trabajo 5');
  await user.click(screen.getAllByRole('checkbox', { name: 'Seleccionar fila' })[5]);
  expect(screen.getByRole('button', { name: 'Acciones (1)' })).toBeTruthy();

  await user.click(screen.getByRole('button', { name: /Filtros avanzados/ }));
  await user.click(await screen.findByRole('menuitem', { name: 'Alcance' }));
  fireEvent.click(await screen.findByRole('menuitemradio', { name: 'Sólo hijos directos' }));
  await waitFor(() => expect(requests.some(params => params.get('directChildrenOnly') === 'true')).toBe(true));
  await screen.findByText('3 coincidencias · 160 en total');
  expect(screen.queryByText('Trabajo 5')).toBeNull();
  expect(screen.getByRole('button', { name: 'Acciones (0)' })).toBeTruthy();
  await user.click(screen.getByRole('checkbox', { name: 'Seleccionar grupo Fallidos / Error' }));
  await screen.findByRole('button', { name: 'Acciones (3)' });
  await user.click(screen.getByRole('button', { name: 'Limpiar selección' }));
  await screen.findByText('Trabajo 5');
  expect(screen.getByRole('button', { name: 'Acciones (0)' })).toBeTruthy();
}, 15_000);

it('conserva motivo y selección ante error y protege el descarte', async () => {
  const confirm = vi.fn().mockRejectedValue(new Error('El trabajo cambió'));
  const close = vi.fn();
  const router = renderProtected(<TraceJobActionDialog action="cancel" ids={[jobs[0].id]} onConfirm={confirm} onClose={close} />);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'M' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  await screen.findByText('El trabajo cambió');
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('M');
  await act(async () => { void router.navigate('/otra'); });
  await userEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).not.toBe('/otra');
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('M');
  fireEvent.click(screen.getByRole('button', { name: 'Volver' }));
  await userEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(close).toHaveBeenCalledOnce());
});

it('evita el doble envío mientras la acción está pendiente', async () => {
  let finish!: () => void;
  const confirm = vi.fn(() => new Promise<void>(resolve => { finish = resolve; }));
  const close = vi.fn();
  renderProtected(<TraceJobActionDialog action="retry" ids={[jobs[0].id]} onConfirm={confirm} onClose={close} />);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'R' } });
  const submit = screen.getByRole('button', { name: 'Reintentar' });
  fireEvent.click(submit); fireEvent.click(submit);
  expect(confirm).toHaveBeenCalledOnce();
  expect(close).not.toHaveBeenCalled();
  await act(async () => { finish(); });
  expect(close).toHaveBeenCalledOnce();
});

it('conserva selección de página, impide incluir no elegibles y limita la selección acumulada a 200', () => {
  const rows = [...jobs.slice(0, 20), jobs[120]];
  const { result, rerender } = renderHook(({ items }) => useTraceJobSelection(root, 'jobs', { status: '', search: '' }, items),
    { initialProps: { items: rows }, wrapper });
  act(() => { result.current.changeSelectedIds(rows.map(row => row.id)); });
  expect(result.current.selected).toHaveLength(20);
  const largePage = Array.from({ length: 201 }, (_, index) => ({ ...jobs[0], id: `trabajo-${index}` }));
  rerender({ items: largePage });
  act(() => { result.current.changeSelectedIds(largePage.map(row => row.id)); });
  expect(result.current.selected).toHaveLength(200);
  act(() => { result.current.changeSelectedIds([]); });
  expect(result.current.selected).toHaveLength(0);
});
