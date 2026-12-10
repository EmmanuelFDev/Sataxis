// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import type { AccountGroupData } from '@/features/persons/accounts/domain/personAccountRecipientTypes';
import * as repository from '../api/accountsRepository';
import type { AccountViewDetail } from '../api/accountContracts';
import { AccountDetailDrawer } from './AccountDetailDrawer';

const view: AccountViewDetail = {
  detail: {
    account: {
      id: '44444444-4444-4444-8444-444444444444', personId: null,
      technicalPlatformId: '66666666-6666-4666-8666-666666666666', technicalPlatformName: 'SQL', technicalPlatformCode: 'SQL',
      personName: null, personEmployeeNumber: null, username: 'cuenta-confirmada', domain: null,
      accountType: 'Personal', status: 'Inactive', lastLoginAt: null, createdOnPlatformAt: '2026-10-01T00:00:00Z', expiresAt: null,
      isPrivileged: false, isTechnical: false, isOrphan: true, source: 'Manual', notes: 'Detalle canónico confirmado',
      createdAt: '2026-11-19T00:00:00Z', createdBy: null, updatedAt: null, updatedBy: null, deletedAt: null, deletedBy: null,
      isDeleted: false, deletionPending: false, deletionTaskId: null, ownershipChangePending: false,
      ownershipChangeTaskId: null, governedOperations: [], pendingOperations: [], rowVersion: 'VERSION-REAL',
    },
    technicalConnections: ['77777777-7777-4777-8777-777777777777', '88888888-8888-4888-8888-888888888888'].map((id, index) => ({
      connectorId: id, connectorCode: `CON${index}`, connectorName: `Conector ${index}`,
      technicalConnectionId: '99999999-9999-4999-8999-999999999999', technicalConnectionCode: 'CONEXION', technicalConnectionName: 'Conexión real',
      externalAccountId: `externa-${index}`, externalAccountIdType: 'SqlTableKey', externalScope: null,
      observedAccountName: null, observedStatus: 'Active', resolutionStatus: 'Verified', source: 'Connector',
      lastReconciledAt: '2026-11-25T12:00:00Z', lastOperationStatus: 'Verified', isDeleted: false, governedOperations: [],
    })),
  }, hasPerson: false, items: [], groups: [],
};
const group: AccountGroupData = { accountId: view.detail.account.id, accountName: 'cuenta-del-resumen',
  status: 'Active', platformName: 'Resumen de Plataforma', accountDeletionPending: false,
  source: { ...view.detail.account, username: 'cuenta-del-resumen', status: 'Active', notes: 'Resumen parcial', rowVersion: 'ANTERIOR' },
  items: [], additionalConnectorIdentities: [] };
const clients: QueryClient[] = [];

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addListener() {}, removeListener() {},
    addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } }));
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
});
afterEach(() => { cleanup(); clients.splice(0).forEach(client => client.clear()); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 120_000 } } });
  clients.push(client);
  return ({ children }: { children: React.ReactNode }) => <MemoryRouter><QueryClientProvider client={client}>{children}</QueryClientProvider></MemoryRouter>;
}

it.each([false, true])('presenta el mismo detalle completo desde catálogo o ficha anidada (anidada: %s)', async nested => {
  let resolve!: (data: AccountViewDetail) => void;
  const load = vi.spyOn(repository, 'loadAccountViewDetail').mockReturnValue(new Promise(done => { resolve = done; }));
  render(<AccountDetailDrawer accountId={nested ? null : group.accountId} accountGroup={nested ? group : null}
    personId="11111111-1111-4111-8111-111111111111" personName="Titular del contexto anterior" onClose={() => {}} readOnly />, { wrapper: wrapper() });
  expect(screen.getByText('Cargando detalle de la Cuenta...')).toBeTruthy();
  expect(screen.queryByText('Resumen parcial')).toBeNull();
  await act(async () => resolve(view));
  await screen.findByText('Detalle canónico confirmado');
  expect(load).toHaveBeenCalledWith(group.accountId, expect.any(AbortSignal));
  expect(screen.queryByText('Titular del contexto anterior')).toBeNull();
  fireEvent.click(screen.getByRole('tab', { name: 'Identidades externas' }));
  expect(screen.getAllByRole('option')).toHaveLength(2);
  expect(screen.getByRole('option', { name: /externa-0 Conexión: Conexión real · Conector: Conector 0/ })).toBeTruthy();
  expect(screen.getByRole('option', { name: /externa-1 Conexión: Conexión real · Conector: Conector 1/ })).toBeTruthy();
});

it('muestra el error de la consulta anidada y permite reintentar sin sustituirlo por un resumen vacío', async () => {
  const load = vi.spyOn(repository, 'loadAccountViewDetail').mockRejectedValueOnce(new Error('Falló el detalle real')).mockResolvedValue(view);
  render(<AccountDetailDrawer accountGroup={group} onClose={() => {}} readOnly />, { wrapper: wrapper() });
  await screen.findByText('Falló el detalle real');
  expect(screen.queryByText('Resumen parcial')).toBeNull();
  expect(screen.queryByRole('tab', { name: 'Identidades externas' })).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: /Reintentar/ }));
  await screen.findByText('Detalle canónico confirmado');
  expect(load).toHaveBeenCalledTimes(2);
});

it('entrega a las acciones los datos confirmados y el estado vigente de la Cuenta', async () => {
  const user = userEvent.setup();
  vi.spyOn(repository, 'loadAccountViewDetail').mockResolvedValue(view);
  const edit = vi.fn();
  render(<AccountDetailDrawer accountGroup={group} onClose={() => {}} onEditAccount={edit}
    onToggleAccountLifecycle={vi.fn()} />, { wrapper: wrapper() });
  await screen.findByText('Detalle canónico confirmado');
  await user.click(screen.getByRole('button', { name: 'Acciones de la Cuenta' }));
  expect(screen.getByRole('menuitem', { name: 'Activar Cuenta' })).toBeTruthy();
  await user.click(screen.getByRole('menuitem', { name: 'Editar Cuenta' }));
  expect(edit).toHaveBeenCalledWith(expect.objectContaining({ id: group.accountId, notes: view.detail.account.notes,
    username: 'cuenta-confirmada', status: 'Inactive', rowVersion: 'VERSION-REAL' }));
});

it('no muestra datos de otra Cuenta durante el cambio de selección', async () => {
  const otherId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
  let resolve!: (data: AccountViewDetail) => void;
  vi.spyOn(repository, 'loadAccountViewDetail').mockImplementation(id => id === otherId
    ? new Promise(done => { resolve = done; }) : Promise.resolve(view));
  const rendered = render(<AccountDetailDrawer accountGroup={group} onClose={() => {}} readOnly />, { wrapper: wrapper() });
  await screen.findByText('Detalle canónico confirmado');
  rendered.rerender(<AccountDetailDrawer accountId={otherId} accountGroup={group} onClose={() => {}} readOnly />);
  expect(screen.queryByText('Detalle canónico confirmado')).toBeNull();
  expect(screen.getByText('Cargando detalle de la Cuenta...')).toBeTruthy();
  await act(async () => resolve({ ...view, detail: { ...view.detail, account: { ...view.detail.account, id: otherId, notes: 'Otra Cuenta' } } }));
  await waitFor(() => expect(screen.getByText('Otra Cuenta')).toBeTruthy());
});
