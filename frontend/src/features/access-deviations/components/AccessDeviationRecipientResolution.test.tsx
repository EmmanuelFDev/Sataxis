// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import * as repository from '../api/accessDeviationsRepository';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import { AccessDeviationRecipientResolution } from './AccessDeviationRecipientResolution';
import { AccessDeviationActionForm } from './AccessDeviationActionForm';

vi.mock('../api/accessDeviationsRepository', () => ({
  getDeviationRecipientAccounts: vi.fn(), getDeviationRecipientCauses: vi.fn(),
}));
vi.mock('@/services/systemTimeZone', () => ({
  useSystemTimeZone: () => ({ data: undefined }),
  formatUtcInSystemTimeZone: (value: string) => value,
}));

const initial = mapAccessDeviation({
  id: 'incidencia', connectorId: 'conector', personId: 'persona', technicalPlatformId: 'plataforma',
  applicationLabel: 'Gestión Comercial', technicalPlatformLabel: 'SQL Server',
  deviationType: 'MissingRecipientAccount', status: 'Open', rowVersion: 'vigente',
});

function setup() {
  function Worker() {
    const location = useLocation();
    return <p>Trabajo {location.state.itemId}</p>;
  }
  function Person() {
    const location = useLocation();
    const state = location.state as { personId?: string; personTab?: string } | null;
    return <p>Identidad {state?.personId} · pestaña {state?.personTab}</p>;
  }
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider>
      <AccessDeviationRecipientResolution deviation={initial} onResolve={vi.fn()} onClose={vi.fn()} />
      <SataxisDialogHost />
    </UnsavedChangesNavigationProvider> },
    { path: '/worker-operations', element: <Worker /> },
    { path: '/persons', element: <Person /> },
  ]);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
}

const scrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
});
afterEach(() => {
  cleanup();
  vi.resetAllMocks();
  if (scrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', scrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it('abre la Identidad titular en el tab Cuentas cuando no hay candidatas', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([]);
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([]);
  setup();

  await userEvent.click(await screen.findByRole('link', { name: 'Identidad' }));

  await screen.findByText('Identidad persona · pestaña accounts');
});

it('explica el destino para el que no existe una Cuenta compatible', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([]);
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([]);
  setup();

  await screen.findByText(/destino requerido \(Gestión Comercial · SQL Server\)/);
});

it('muestra el alcance pendiente aunque la Identidad todavía no tenga una Cuenta candidata', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([]);
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([
    { id: 'registro', originTaskId: 'formal-1', effectiveAt: '2026-11-17T03:00:00Z', grantTargetCount: 1 },
  ]);
  setup();
  await screen.findByText(/No hay cuentas activas compatibles/);
  const causes = await screen.findByRole('list', { name: 'Operaciones con acceso pendiente' });
  expect(within(causes).getByText(/1 destino de alta/)).toBeTruthy();
  await userEvent.click(within(causes).getByRole('link', { name: 'Ver operación de origen' }));
  await screen.findByText('Trabajo formal-1');
});

it('permite recuperar las causas cuando falla la primera lectura', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([]);
  vi.mocked(repository.getDeviationRecipientCauses).mockRejectedValueOnce(new Error('Consulta fallida')).mockResolvedValueOnce([
    { id: 'registro', originTaskId: 'formal-1', effectiveAt: '2026-11-17T03:00:00Z', grantTargetCount: 2 },
  ]);
  setup();
  await screen.findByRole('alert', { name: '' });
  await userEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
  await screen.findByText(/2 destinos de alta/);
  expect(repository.getDeviationRecipientCauses).toHaveBeenCalledTimes(2);
});

it('protege la Cuenta elegida al navegar al origen y permite salir mediante un solo descarte', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([
    { id: 'cuenta', username: 'cuenta.prueba', personId: 'persona', technicalPlatformId: 'plataforma', status: 'Active', connectorId: 'conector', connectorName: 'SQL Comercial', technicalConnectionId: 'conexion', technicalConnectionName: 'Conexión Comercial', domain: 'LAB' },
  ]);
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([
    { id: 'registro', originTaskId: 'formal-1', effectiveAt: '2026-11-17T03:00:00Z', grantTargetCount: 2 },
  ]);
  setup();
  const selector = await screen.findByRole('combobox');
  await waitFor(() => expect(selector).toHaveProperty('disabled', false));
  fireEvent.keyDown(selector, { key: 'ArrowDown' });
  const option = await screen.findByRole('option', { name: 'LAB\\cuenta.prueba · SQL Comercial · Conexión Comercial' });
  await waitFor(() => expect(repository.getDeviationRecipientAccounts).toHaveBeenCalledTimes(2));
  fireEvent.keyDown(option, { key: 'Enter' });
  await waitFor(() => expect(selector.textContent).toBe('LAB\\cuenta.prueba · SQL Comercial · Conexión Comercial'));

  const link = screen.getByRole('link', { name: 'Ver operación de origen' });
  await userEvent.click(link);
  let discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await userEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(selector.textContent).toBe('LAB\\cuenta.prueba · SQL Comercial · Conexión Comercial');
  await userEvent.click(link);
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await userEvent.click(within(discard).getByRole('button', { name: 'Descartar' }));
  await screen.findByText('Trabajo formal-1');
});

it('conserva al Usuario elegido cuando se rechaza el descarte o falla la reasignación', async () => {
  vi.stubGlobal('IntersectionObserver', class { observe() {} disconnect() {} });
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([
    { id: 'registro', originTaskId: 'formal-1', effectiveAt: '2026-11-17T03:00:00Z', grantTargetCount: 1 },
  ]);
  const user = { id: 'otro-operador', username: 'operador.nuevo', eligible: true };
  const apiMock = vi.spyOn(api, 'raw').mockResolvedValue({ users: { items: [user], total: 1, page: 1, pageSize: 30 } });
  const submit = vi.fn().mockRejectedValueOnce(new Error('Conflicto')).mockResolvedValueOnce(undefined);
  const close = vi.fn();
  const success = vi.fn();
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <AccessDeviationActionForm deviation={initial} action="assign" title="Enviar a revisión" onSubmit={submit}
      onSuccess={success} onClose={close} />
    <SataxisDialogHost />
  </UnsavedChangesNavigationProvider> }]);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  try {
    render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
    const assignee = () => screen.getByRole('combobox', { name: 'Usuario responsable' });
    await screen.findByRole('combobox', { name: 'Usuario responsable' });
    fireEvent.keyDown(assignee(), { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'operador.nuevo' }), { key: 'Enter' });
    await waitFor(() => expect(assignee().textContent).toBe('operador.nuevo'));
    const editor = screen.getByRole('dialog', { name: 'Enviar a revisión' });
    await userEvent.click(within(editor).getByRole('button', { name: 'Cancelar' }));
    const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
    await userEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
    expect(close).not.toHaveBeenCalled();
    expect(assignee().textContent).toBe('operador.nuevo');

    async function confirm() {
      await userEvent.click(within(editor).getByRole('button', { name: 'Guardar' }));
      return screen.findByRole('dialog', { name: 'Confirmar cambios' });
    }
    const first = await confirm();
    await userEvent.type(within(first).getByRole('textbox', { name: /^Motivo/ }), 'Revisión de Cuenta');
    await userEvent.click(within(first).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
    expect(assignee().textContent).toBe('operador.nuevo');
    const second = await confirm();
    expect((within(second).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Revisión de Cuenta');
    await userEvent.click(within(second).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(success).toHaveBeenCalledTimes(1));
    expect(submit).toHaveBeenLastCalledWith({ ...initial, assignedSysUserId: user.id }, 'assign', 'Revisión de Cuenta');
  } finally {
    client.clear();
    apiMock.mockRestore();
    vi.unstubAllGlobals();
  }
});

it('conserva la Cuenta seleccionada si falla el refresco y permite recuperar las candidatas', async () => {
  vi.mocked(repository.getDeviationRecipientAccounts).mockResolvedValue([
    { id: 'cuenta', username: 'ana', domain: 'COMERCIAL', personId: 'persona', technicalPlatformId: 'plataforma',
      status: 'Active', connectorId: 'conector', connectorName: 'SQL Comercial',
      technicalConnectionId: 'conexion', technicalConnectionName: 'Conexión Comercial' },
  ]);
  vi.mocked(repository.getDeviationRecipientCauses).mockResolvedValue([]);
  setup();
  const user = userEvent.setup();
  const selector = await screen.findByRole('combobox');
  fireEvent.keyDown(selector, { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'COMERCIAL\\ana · SQL Comercial · Conexión Comercial' }), { key: 'Enter' });
  await waitFor(() => expect(selector.textContent).toBe('COMERCIAL\\ana · SQL Comercial · Conexión Comercial'));
  vi.mocked(repository.getDeviationRecipientAccounts).mockRejectedValueOnce(new Error('No se pudieron refrescar las Cuentas.'));
  fireEvent.keyDown(selector, { key: 'ArrowDown' });
  await screen.findByText('No se pudieron refrescar las Cuentas.');
  expect(selector.isConnected).toBe(true);
  expect(selector.textContent).toBe('COMERCIAL\\ana · SQL Comercial · Conexión Comercial');
  fireEvent.keyDown(screen.getByRole('option', { name: 'COMERCIAL\\ana · SQL Comercial · Conexión Comercial' }), { key: 'Escape' });
  await waitFor(() => expect(screen.queryByRole('listbox')).toBeNull());
  expect(screen.getByRole('button', { name: 'Guardar' })).toHaveProperty('disabled', true);
  await user.click(screen.getByRole('button', { name: 'Reintentar' }));
  await waitFor(() => expect(screen.queryByText('No se pudieron refrescar las Cuentas.')).toBeNull());
  expect(screen.getByRole('combobox').textContent).toBe('COMERCIAL\\ana · SQL Comercial · Conexión Comercial');
  expect(screen.getByRole('button', { name: 'Guardar' })).toHaveProperty('disabled', false);
});
