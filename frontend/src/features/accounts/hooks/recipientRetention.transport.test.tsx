// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ExecutionQueueRealtimeProvider } from '@/shared/governed-operations/ExecutionQueueRealtimeProvider';
import { configureBrowserQueryFocus } from '@/shared/query/browserQueryFocus';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useSystemSettings } from '@/features/system-settings/hooks/useSystemSettings';
import { emptyDemoStatus, emptyProcessIdentities } from '@/features/system-settings/systemSettingsModel';
import { ConnectorRecipientRetentionSection } from '@/features/connectors/components/ConnectorRecipientRetentionSection';
import { usePersonAccountsTabQuery } from '@/features/persons/accounts/hooks/usePersonAccountsTabQuery';
import { useAccountViewDetail } from './useAccountViewDetail';
import type { Account, AccountViewDetail } from '../api/accountContracts';
import type { RecipientAssociationPresentation } from '../domain/recipientAssociationPresentation';
import type { RecipientRetentionMode } from '../domain/recipientRetentionPolicy';

interface TestConnection {
  url: string;
  handlers: Map<string, (payload: unknown) => void>;
  reconnected: () => void;
}
const network = vi.hoisted(() => ({ raw: vi.fn(), post: vi.fn(), account: vi.fn(),
  connections: [] as TestConnection[], disconnected: false }));
vi.mock('@/services/api', () => ({ api: { raw: network.raw, post: network.post },
  getApiBaseUrl: async () => 'http://localhost', getToken: () => 'token-de-prueba', notifyUnauthorized: vi.fn() }));
vi.mock('../api/accountsRepository', () => ({ loadAccountViewDetail: network.account }));
vi.mock('@/features/persons/api/personMainAccountRepository', () => ({ getPersonMainAccount: async () => undefined }));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: { id: 'usuario-193', roles: [] }, sessionExpired: false, loginEventId: 1 }),
  useResourcePermission: (key: string) => key === 'Configuration.ManageGovernance',
  useGrantedResourcePermissions: () => ['Configuration.ManageGovernance'],
  useRefreshResourcePermissionsWhileEditing: () => undefined,
}));
vi.mock('@/shared/governed-operations/useRealtimeSessionScope', () => ({ useRealtimeSessionScope: () => 'retencion-193' }));
vi.mock('@microsoft/signalr', () => ({ LogLevel: { None: 6 }, HubConnectionBuilder: class {
  private url = '';
  withUrl(url: string) { this.url = url; return this; }
  withAutomaticReconnect() { return this; }
  configureLogging() { return this; }
  build() {
    const connection: TestConnection = { url: this.url, handlers: new Map(), reconnected: () => {} };
    network.connections.push(connection);
    return { on: (name: string, callback: (payload: unknown) => void) => connection.handlers.set(name, callback),
      onclose: vi.fn(), onreconnecting: vi.fn(), onreconnected: (callback: () => void) => { connection.reconnected = callback; },
      start: async () => { if (network.disconnected) throw new Error('Canal de eventos sin conexión'); }, stop: async () => {} };
  }
} }));

const accountId = '11111111-1111-4111-8111-111111111111';
const personId = '22222222-2222-4222-8222-222222222222';
const appId = '33333333-3333-4333-8333-333333333333';
const connectorId = '44444444-4444-4444-8444-444444444444';
const streamId = '55555555-5555-4555-8555-555555555555';
const account: Account = { id: accountId, personId, technicalPlatformId: connectorId,
  technicalPlatformName: 'SQL', technicalPlatformCode: 'SQL', personName: 'Persona', personEmployeeNumber: '193',
  username: 'cuenta-193', domain: null, accountType: 'Personal', status: 'Active', lastLoginAt: null,
  createdOnPlatformAt: null, expiresAt: null, isPrivileged: false, isTechnical: false, isOrphan: false,
  source: 'Manual', notes: '', createdAt: '2026-12-03T00:00:00Z', createdBy: null, updatedAt: null,
  updatedBy: null, deletedAt: null, deletedBy: null, isDeleted: false, deletionPending: false,
  deletionTaskId: null, ownershipChangePending: false, ownershipChangeTaskId: null,
  governedOperations: [], pendingOperations: [], rowVersion: 'version-original' };
let mode: 'Keep' | 'Retire';
let linked: boolean;
const clients: QueryClient[] = [];
const channels: TestBroadcastChannel[] = [];
const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');

class TestBroadcastChannel {
  onmessage: ((event: MessageEvent) => void) | null = null;
  constructor(readonly name: string) { channels.push(this); }
  postMessage(data: unknown) { channels.filter(channel => channel !== this && channel.name === this.name)
    .forEach(channel => channel.onmessage?.({ data } as MessageEvent)); }
  close() { const index = channels.indexOf(this); if (index >= 0) channels.splice(index, 1); }
}
function associations(): RecipientAssociationPresentation[] {
  return linked ? [{ accountId, businessApplicationId: appId, applicationName: 'Aplicación', connectorId,
    connectorName: 'Conector', hasRecipient: true, group: mode === 'Keep' ? 'Retained' : 'Pending',
    expectedRoleCount: 0, expectedPermissionCount: 0, observedRoleCount: 0, observedPermissionCount: 0,
    observationCoverage: 'VerifiedRegisteredAbsence', lastObservedAt: '2026-12-03T00:00:00Z',
    hasFutureNeed: false, blockingTaskCount: 0, reason: mode,
    policy: { configuredMode: 'Inherit', generalMode: mode, effectiveMode: mode, source: 'General', generalVersion: mode, isValid: true }, access: [] }] : [];
}
function view(): AccountViewDetail {
  return { detail: { account, technicalConnections: [] }, hasPerson: true, groups: [], items: [],
    expectedCalculationAvailable: true, associations: associations() };
}
function snapshot() {
  return { rowVersion: mode, utc: '2026-12-03T00:00:00Z', settings: {
    'AccountRecipientRetention.Mode': { value: mode, requiredWritePermission: 'Configuration.ManageGovernance' }, GovernanceOperationReasonMode: { value: 'Hidden' },
    AllowInternalUsers: { value: 'true' },
    SystemTimeZoneId: { value: 'Argentina Standard Time' } }, demo: emptyDemoStatus, processIdentities: emptyProcessIdentities,
    worker: { threads: 1, pollIntervalSeconds: 20, lockMinutes: 5, paused: false, logLevel: 'Information',
      configVersion: 1, queues: [{ queueName: 'default', enabled: true, maxConcurrency: 1, priority: 1 }] } };
}
function Surface({ label, settings = false }: { label: string; settings?: boolean }) {
  const detail = useAccountViewDetail(accountId);
  const person = usePersonAccountsTabQuery(personId);
  const [draft, setDraft] = useState<RecipientRetentionMode | ''>('Inherit');
  return <section data-testid={label}>
    <output data-testid={`${label}-account`}>{detail.data?.associations?.[0]?.group ?? (detail.data ? 'Empty' : 'Loading')}</output>
    <output data-testid={`${label}-person`}>{person.accountGroups[0]?.associations?.[0]?.group ?? (person.isLoading ? 'Loading' : 'Empty')}</output>
    <ConnectorRecipientRetentionSection value={draft} onChange={setDraft} disabled={false} />
    {settings && <Settings />}
  </section>;
}
function Settings() {
  const state = useSystemSettings();
  return <><output data-testid="settings-mode">{state.value('AccountRecipientRetention.Mode')}</output>
    <button onClick={() => state.setValue('AccountRecipientRetention.Mode', 'Retire')}>Cambiar regla general</button>
    <button onClick={() => void state.saveAll()} disabled={state.busyAction !== null}>Guardar configuración de prueba</button>
    <SataxisDialogHost /></>;
}
function mount(label: string, settings = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, refetchInterval: false, gcTime: 0 } } });
  clients.push(client);
  const router = createMemoryRouter([{ path: '/', element: <ExecutionQueueRealtimeProvider>
    <UnsavedChangesNavigationProvider><Surface label={label} settings={settings} /></UnsavedChangesNavigationProvider>
  </ExecutionQueueRealtimeProvider> }]);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  return client;
}
function send(cursor: number, kind: 'AccountRecipientRetentionPolicy' | 'ApplicationConnectorAccountRecipient', all = false) {
  const connections = network.connections.filter(connection => connection.url.endsWith('/api/hubs/governedoperations'));
  const targets = all ? connections : connections.slice(0, 1);
  act(() => targets.forEach(connection => connection.handlers.get('governedOperationsDelta')?.({ streamId, cursor,
    changes: [{ entityType: kind, changeKind: 'ListComposition' }] })));
}

beforeEach(() => {
  mode = 'Keep'; linked = true; network.disconnected = false;
  vi.stubGlobal('BroadcastChannel', TestBroadcastChannel);
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} unobserve() {} });
  vi.spyOn(console, 'warn').mockImplementation(() => {});
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  configureBrowserQueryFocus(); window.dispatchEvent(new Event('focus'));
  network.account.mockImplementation(async () => view());
  network.raw.mockImplementation(async (url: string) => {
    if (url === '/api/configuration') return snapshot();
    if (url === '/api/connectors/recipientretentiondefaults') return { mode, version: mode, isValid: true };
    if (url.endsWith('/applicationconnectoraccountrecipients')) return { items: [], expectedAccess: [], associations: associations(),
      expectedCalculationAvailable: true, allowAccountReuseOnReplication: false };
    if (url.endsWith('/accounts')) return [{ ...account, technicalPlatform: 'SQL' }];
    return [];
  });
  network.post.mockImplementation(async () => { mode = 'Retire'; return snapshot(); });
});
afterEach(() => {
  cleanup(); clients.splice(0).forEach(client => client.clear()); channels.splice(0);
  network.connections.splice(0); network.raw.mockReset(); network.post.mockReset(); network.account.mockReset();
  localStorage.clear(); sessionStorage.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it.each(['normal', 'sin BroadcastChannel', 'sin almacenamiento', 'sin coordinación'])(
  'dos pestañas actualizan Cuenta, Persona y regla sin polling (%s)', async transport => {
    if (transport === 'sin BroadcastChannel' || transport === 'sin coordinación') vi.stubGlobal('BroadcastChannel', undefined);
    if (transport === 'sin almacenamiento' || transport === 'sin coordinación')
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('Almacenamiento no disponible'); });
    else {
      const original = Storage.prototype.setItem;
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(function(this: Storage, key, value) {
        original.call(this, key, value);
        queueMicrotask(() => window.dispatchEvent(new StorageEvent('storage', { key, newValue: value })));
      });
    }
    const first = mount('primera'); const second = mount('segunda');
    await waitFor(() => expect(screen.getByTestId('primera-account').textContent).toBe('Retained'));
    await waitFor(() => expect(screen.getByTestId('segunda-person').textContent).toBe('Retained'));
    await waitFor(() => expect(network.connections.filter(connection => connection.handlers.has('governedOperationsDelta')).length).toBe(2));
    mode = 'Retire'; send(1, 'AccountRecipientRetentionPolicy', transport === 'sin coordinación');
    await waitFor(() => {
      for (const label of ['primera', 'segunda']) {
        expect(screen.getByTestId(`${label}-account`).textContent).toBe('Pending');
        expect(screen.getByTestId(`${label}-person`).textContent).toBe('Pending');
        const section = within(screen.getByTestId(label));
        expect(section.getByText('Retirar el vínculo con la Aplicación', { selector: 'dd' })).toBeTruthy();
        expect(section.getByText('Comportamiento heredado', { selector: 'dt' })).toBeTruthy();
        expect(section.getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' }).textContent).toContain('Usar configuración general');
      }
    });
    linked = false; send(2, 'ApplicationConnectorAccountRecipient', transport === 'sin coordinación');
    await waitFor(() => {
      for (const label of ['primera', 'segunda']) {
        expect(screen.getByTestId(`${label}-account`).textContent).toBe('Empty');
        expect(screen.getByTestId(`${label}-person`).textContent).toBe('Empty');
      }
    });
    expect(first.getQueryData<AccountViewDetail>(DOMAIN_QUERIES.accounts.keys.viewDetail(accountId))?.associations).toHaveLength(0);
    expect(second.getQueryData<AccountViewDetail>(DOMAIN_QUERIES.accounts.keys.viewDetail(accountId))?.associations).toHaveLength(0);
  }, 15000,
);

it('la respuesta HTTP del guardado recupera las dependencias aunque SignalR no conecte', async () => {
  network.disconnected = true;
  mount('sin-eventos', true);
  await screen.findByText('Keep', { selector: '[data-testid="settings-mode"]' });
  await waitFor(() => expect(screen.getByTestId('sin-eventos-person').textContent).toBe('Retained'));
  fireEvent.click(screen.getByRole('button', { name: 'Cambiar regla general' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración de prueba' }));
  const dialog = await screen.findByRole('dialog', { name: 'Revisar vínculos existentes' });
  fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: 'Save' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(screen.getByTestId('sin-eventos-account').textContent).toBe('Pending'));
  await waitFor(() => expect(screen.getByTestId('sin-eventos-person').textContent).toBe('Pending'));
  expect(within(screen.getByTestId('sin-eventos')).getByText('Retirar el vínculo con la Aplicación', { selector: 'dd' })).toBeTruthy();
  const surface = within(screen.getByTestId('sin-eventos'));
  expect(surface.getByText('Comportamiento heredado', { selector: 'dt' })).toBeTruthy();
  expect(surface.getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' }).textContent).toContain('Usar configuración general');
  expect(network.post).toHaveBeenCalledTimes(1);
}, 15000);

it('descarta HTTP atrasado, difiere sin foco y recupera tras reconectar conservando la selección local', async () => {
  const client = mount('recuperacion');
  await waitFor(() => expect(screen.getByTestId('recuperacion-account').textContent).toBe('Retained'));
  const control = within(screen.getByTestId('recuperacion')).getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' });
  fireEvent.keyDown(control, { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'Conservar el vínculo con la Aplicación' }), { key: 'Enter' });
  const previous = view(); let finishOld!: (value: AccountViewDetail) => void;
  network.account.mockImplementationOnce(() => new Promise<AccountViewDetail>(resolve => { finishOld = resolve; }));
  const oldRead = client.refetchQueries({ queryKey: DOMAIN_QUERIES.accounts.keys.viewDetail(accountId) });
  await waitFor(() => expect(finishOld).toBeTypeOf('function'));
  mode = 'Retire'; send(1, 'AccountRecipientRetentionPolicy');
  await waitFor(() => expect(screen.getByTestId('recuperacion-account').textContent).toBe('Pending'), { timeout: 4000 });
  await act(async () => { finishOld(previous); await oldRead; });
  expect(screen.getByTestId('recuperacion-account').textContent).toBe('Pending');
  act(() => window.dispatchEvent(new Event('blur')));
  linked = false; const reads = network.account.mock.calls.length;
  send(2, 'ApplicationConnectorAccountRecipient');
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 100)); });
  expect(network.account).toHaveBeenCalledTimes(reads);
  act(() => window.dispatchEvent(new Event('focus')));
  await waitFor(() => expect(screen.getByTestId('recuperacion-account').textContent).toBe('Empty'));
  await waitFor(() => expect(screen.getByTestId('recuperacion-person').textContent).toBe('Empty'));
  linked = true;
  act(() => network.connections.filter(connection => connection.handlers.has('governedOperationsDelta')).forEach(connection => connection.reconnected()));
  await waitFor(() => expect(screen.getByTestId('recuperacion-account').textContent).toBe('Pending'), { timeout: 4000 });
  await waitFor(() => expect(screen.getByTestId('recuperacion-person').textContent).toBe('Pending'));
  expect(within(screen.getByTestId('recuperacion')).getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' }).textContent)
    .toBe('Conservar el vínculo con la Aplicación');
}, 15000);
