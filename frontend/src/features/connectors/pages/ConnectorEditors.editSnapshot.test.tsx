// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, MemoryRouter, RouterProvider, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { toast } from 'sonner';
import { api, ApiError } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { reconcileGovernedOperationsDelta } from '@/shared/governed-operations/governedOperationsRealtimeReconciler';
import type { Connector, TechnicalConnection } from '../connectorTypes';
import type { TechnicalCatalogTableItem } from '../api/technicalCatalogTableRepository';
import { ConnectorsPage } from './ConnectorsPage';
import { TechnicalConnectionsPage } from './TechnicalConnectionsPage';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: null }),
  useResourcePermission: () => true,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, mode: 'Immediate', requiredApprovalCount: 0,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));
vi.mock('@/features/access-approval-policy/api/accessApprovalPolicyRepository', () => ({
  getAccessApprovalPolicy: async () => ({ actionPolicies: [] }),
}));

const connection: TechnicalConnection = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version-ficha', code: 'CONEXION', name: 'Conexión de prueba',
  type: 'GenericFile', technicalPlatformId: '33333333-3333-4333-8333-333333333333',
  technicalPlatformName: 'Plataforma de prueba', status: 'Active', description: 'Descripción leída', configuration: {},
};
const connector: Connector = {
  id: '22222222-2222-4222-8222-222222222222', rowVersion: 'version-ficha', code: 'CONECTOR', name: 'Conector de prueba',
  type: 'GenericFile', technicalConnectionId: connection.id, technicalPlatformId: connection.technicalPlatformId,
  status: 'Active', description: 'Descripción leída', configurationJson: '{}',
};
type Kind = 'connectors' | 'technicalconnections';
let remoteConnector: Connector;
let remoteConnection: TechnicalConnection;
let client: QueryClient;
let deferredDetailKind: Kind | null;
let releaseDeferredDetail: (() => void) | null;
let deferredDetail: Promise<void> | null;
let deferredCatalogKind: Kind | null;
let deferredCatalog: Promise<void> | null;
let alternateConnection: TechnicalConnection | undefined;
let acceptConnectorSave: boolean;
let omitTableRows: Kind | null;
let retentionGeneralMode: 'Keep' | 'Retire';
const originalScrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');

function item(kind: Kind) { return kind === 'connectors' ? connector : connection; }
function navigationState(kind: Kind, mode: 'view' | 'edit') {
  return { [kind === 'connectors' ? 'connectorId' : 'technicalConnectionId']: item(kind).id, mode };
}
function Navigation({ kind }: { kind: Kind }) {
  const navigate = useNavigate();
  return <>
    <button onClick={() => navigate(`/${kind}`, { state: navigationState(kind, 'view') })}>Reabrir ficha</button>
    <button onClick={() => navigate(`/${kind}`, { state: navigationState(kind, 'edit') })}>Editar desde navegación</button>
  </>;
}
function open(kind: Kind) {
  render(<MemoryRouter initialEntries={[{ pathname: `/${kind}`, state: navigationState(kind, 'view') }]}>
    <QueryClientProvider client={client}>
      <Navigation kind={kind} />
      {kind === 'connectors' ? <ConnectorsPage /> : <TechnicalConnectionsPage />}
      <SataxisDialogHost />
    </QueryClientProvider>
  </MemoryRouter>);
}
function openList(kind: Kind) {
  render(<MemoryRouter initialEntries={[`/${kind}`]}>
    <QueryClientProvider client={client}>
      <Navigation kind={kind} />
      {kind === 'connectors' ? <ConnectorsPage /> : <TechnicalConnectionsPage />}
      <SataxisDialogHost />
    </QueryClientProvider>
  </MemoryRouter>);
}
function detailReads(kind: Kind) {
  return vi.mocked(api.raw).mock.calls.filter(([url]) => url === `/api/${kind}/${item(kind).id}/operationaldetail`);
}
function tableReads(kind: Kind) {
  return vi.mocked(api.raw).mock.calls.filter(([url]) => url.startsWith(`/api/${kind}/table?`));
}
function tableItem(value: Connector): TechnicalCatalogTableItem {
  return { id: value.id, rowVersion: 'version-tabla', code: value.code ?? '', name: value.name ?? '',
    type: value.type ?? '', description: value.description ?? '', status: value.status ?? '',
    technicalPlatformId: value.technicalPlatformId ?? null, technicalPlatformCode: 'PLATAFORMA', technicalPlatformName: 'Plataforma de prueba',
    technicalConnectionId: value.technicalConnectionId ?? null, technicalConnectionCode: 'CONEXION', technicalConnectionName: 'Conexión de prueba',
    connectorCount: 1, environment: 'Production', creationPending: false, createdAt: '2026-11-10T12:00:00Z', updatedAt: null,
    usedForAuthentication: false, authenticationEnabled: false, deletionPending: false, deletionTaskId: null,
    governedOperations: value.governedOperations ?? [], pendingOperations: value.pendingOperations ?? [] };
}
function writes(kind: Kind) {
  return vi.mocked(api.raw).mock.calls.filter(([url, options]) => url === `/api/${kind}/${item(kind).id}` && options?.method === 'PATCH');
}
async function descriptionField() {
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Descripción' }),
    JSON.stringify(vi.mocked(api.raw).mock.calls.map(([url]) => url))).not.toBeNull());
  return screen.getByRole('textbox', { name: 'Descripción' });
}

beforeEach(() => {
  client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  remoteConnector = { ...connector };
  remoteConnection = { ...connection };
  deferredDetailKind = null;
  releaseDeferredDetail = null;
  deferredDetail = null;
  deferredCatalogKind = null;
  deferredCatalog = null;
  alternateConnection = undefined;
  acceptConnectorSave = false;
  omitTableRows = null;
  retentionGeneralMode = 'Retire';
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 500 });
  vi.spyOn(api, 'post').mockImplementation(async (url, ids) => {
    if (url.endsWith('/states') && Array.isArray(ids)) return ids.map(entityId => ({
      entityId, isDeleted: false, governedOperations: [], pendingOperations: [],
    }));
    throw new Error(`Petición inesperada en la prueba: ${url}`);
  });
  vi.spyOn(api, 'raw').mockImplementation(async (url, options) => {
    if (url === '/api/connectors/recipientretentiondefaults') return { mode: retentionGeneralMode, version: retentionGeneralMode + ':initial', isValid: true };
    if (url === '/api/accountpolicies') return {
      connectorId: null,
      mode: 'Global',
      source: 'Global',
      policy: { expression: '{{EmployeeNumber}}', caseSensitive: false },
      revision: 'account-policy-initial',
      requiredVariables: [],
      coverageMessage: '',
    };
    if (options?.method === 'PATCH') {
      if (acceptConnectorSave && url === `/api/connectors/${connector.id}`) {
        remoteConnector = { ...remoteConnector, technicalConnectionId: alternateConnection?.id, rowVersion: 'version-guardada' };
        return remoteConnector;
      }
      throw new ApiError(409, 'La entidad cambió. Se conserva el borrador.');
    }
    if (url === '/api/connectors/catalog') return { tipos: [{ type: 'GenericFile', label: 'Archivo', realRoutine: '', reads: [], productionRequired: [], output: '' }] };
    if (url === `/api/connectors/${connector.id}/operationaldetail`) {
      if (deferredDetailKind === 'connectors' && deferredDetail) await deferredDetail;
      return remoteConnector;
    }
    if (url === `/api/technicalconnections/${connection.id}/operationaldetail`) {
      if (deferredDetailKind === 'technicalconnections' && deferredDetail) await deferredDetail;
      return remoteConnection;
    }
    if (url.startsWith('/api/connectors/table?')) {
      if (deferredCatalogKind === 'connectors' && deferredCatalog) await deferredCatalog;
      const query = new URL(url, 'http://localhost').searchParams;
      return { items: omitTableRows === 'connectors' ? [] : [tableItem(remoteConnector)], total: 1, totalCount: 1, page: Number(query.get('page')), pageSize: Number(query.get('pageSize')) };
    }
    if (url.startsWith('/api/technicalconnections/table?')) {
      if (deferredCatalogKind === 'technicalconnections' && deferredCatalog) await deferredCatalog;
      const items: TechnicalConnection[] = [{ ...remoteConnection, rowVersion: 'version-tabla' }];
      if (alternateConnection) items.push(alternateConnection);
      const query = new URL(url, 'http://localhost').searchParams;
      return { items: omitTableRows === 'technicalconnections' ? [] : items.map(tableItem), total: items.length, totalCount: items.length, page: Number(query.get('page')), pageSize: Number(query.get('pageSize')) };
    }
    if (url.endsWith('/governedstates') || url.endsWith('/operationconfigurations')) return [];
    if (url.includes('/runs?')) return { items: [], total: 0, page: 1, pageSize: 8 };
    if (url.startsWith('/api/technicalplatforms?')) return { items: [], total: 0, page: 1, pageSize: 40 };
    if (url === '/api/systemTimeZone') return { id: 'UTC', displayName: 'UTC', ianaId: 'UTC', currentUtcOffset: '+00:00', utcNow: '2026-11-10T12:00:00Z', localNow: '2026-11-10T12:00:00' };
    throw new Error(`Petición inesperada en la prueba: ${url}`);
  });
});
afterEach(() => {
  cleanup();
  client.clear();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  if (originalScrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScrollIntoView);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it.each<Kind>(['connectors', 'technicalconnections'])('el refresco conserva filas y menú hasta recibir el catálogo actualizado (%s)', async kind => {
  openList(kind);
  const itemName = item(kind).name ?? '';
  await screen.findByText(itemName);
  const actions = screen.getByRole('button', { name: 'Acciones' });
  await waitFor(() => expect(actions.hasAttribute('disabled')).toBe(false));
  await userEvent.setup().click(actions);
  const menu = await screen.findByRole('menu');
  const previousReads = tableReads(kind).length;
  deferredCatalogKind = kind;
  let release!: () => void;
  deferredCatalog = new Promise<void>(resolve => { release = resolve; });
  remoteConnector = { ...remoteConnector, name: 'Nombre remoto actualizado' };
  remoteConnection = { ...remoteConnection, name: 'Nombre remoto actualizado' };
  const domain = kind === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  let refresh!: Promise<void>;
  act(() => { refresh = client.invalidateQueries({ queryKey: domain.keys.table }); });
  await waitFor(() => expect(tableReads(kind).length).toBeGreaterThan(previousReads));
  expect(menu.isConnected).toBe(true);
  expect(screen.queryByText(itemName)).not.toBeNull();
  expect(document.querySelector('.MuiDataGrid-root')?.getAttribute('aria-busy')).toBe('false');
  await act(async () => { release(); await refresh; });
  await screen.findByText('Nombre remoto actualizado');
  expect(menu.isConnected).toBe(true);
});

it('muestra el toast de promesa y el loading local mientras prueba la conexión', async () => {
  let resolvePreview!: (value: { message: string }) => void;
  const preview = new Promise<{ message: string }>(resolve => { resolvePreview = resolve; });
  vi.mocked(api.post).mockImplementation(async (url, body) => {
    if (url === `/api/connectors/${connector.id}/preview`) return preview;
    if (url.endsWith('/states') && Array.isArray(body)) return body.map(entityId => ({
      entityId, isDeleted: false, governedOperations: [], pendingOperations: [],
    }));
    throw new Error(`Petición inesperada en la prueba: ${url}`);
  });
  const toastCustom = vi.spyOn(toast, 'custom');
  open('connectors');

  const testButton = await screen.findByRole('button', { name: 'Probar conexión' });
  await waitFor(() => expect((testButton as HTMLButtonElement).disabled).toBe(false));
  const previousToasts = toastCustom.mock.calls.length;
  fireEvent.click(testButton);

  expect(testButton.getAttribute('aria-busy')).toBe('true');
  expect((testButton as HTMLButtonElement).disabled).toBe(true);
  expect(testButton.textContent).toContain('Probar conexión');
  expect(testButton.querySelector('svg.animate-spin')).toBeTruthy();
  expect(toastCustom.mock.calls.length).toBeGreaterThan(previousToasts);
  fireEvent.click(testButton);
  expect(vi.mocked(api.post).mock.calls.filter(([url]) => url === `/api/connectors/${connector.id}/preview`)).toHaveLength(1);

  resolvePreview({ message: 'Conexión validada.' });
  await waitFor(() => expect(testButton.getAttribute('aria-busy')).toBe('false'));
  expect((testButton as HTMLButtonElement).disabled).toBe(false);
  expect(testButton.querySelector('svg.animate-spin')).toBeNull();
});

it.each<Kind>(['connectors', 'technicalconnections'])('un error al refrescar conserva la fila, el borrador y su selección (%s)', async kind => {
  open(kind);
  const description = await descriptionField();
  fireEvent.click(screen.getByText('Editar desde navegación'));
  await screen.findByRole('button', { name: 'Guardar' });
  fireEvent.change(description, { target: { value: 'Borrador durante refresco' } });
  const previousReads = tableReads(kind).length;
  deferredCatalogKind = kind;
  let reject!: (error: Error) => void;
  deferredCatalog = new Promise<void>((_resolve, fail) => { reject = fail; });
  const domain = kind === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  let refresh!: Promise<void>;
  act(() => { refresh = client.invalidateQueries({ queryKey: domain.keys.table }); });
  await waitFor(() => expect(tableReads(kind).length).toBeGreaterThan(previousReads));
  await act(async () => { reject(new Error('Fallo controlado al actualizar el catálogo')); await refresh; });
  expect((description as HTMLTextAreaElement).value).toBe('Borrador durante refresco');
  expect(screen.queryByRole('button', { name: 'Guardar' })).not.toBeNull();
  expect(document.querySelector('.MuiDataGrid-root')?.getAttribute('aria-busy')).toBe('false');
  expect(screen.queryAllByText(item(kind).name ?? '').length).toBeGreaterThan(0);
});

it.each<Kind>(['connectors', 'technicalconnections'])('abrir y cerrar el detalle conserva la tabla y no relee el catálogo (%s)', async kind => {
  openList(kind);
  const itemName = item(kind).name ?? item(kind).code ?? '';
  await screen.findByText(itemName);
  const readsBeforeOpen = tableReads(kind).length;
  deferredDetailKind = kind;
  deferredDetail = new Promise<void>(resolve => { releaseDeferredDetail = resolve; });

  fireEvent.click(screen.getByText(itemName));
  await waitFor(() => expect(detailReads(kind)).toHaveLength(1));
  expect(tableReads(kind)).toHaveLength(readsBeforeOpen);
  expect(document.querySelector('.MuiDataGrid-root')?.getAttribute('aria-busy')).toBe('false');
  expect(screen.queryByText(itemName)).not.toBeNull();

  releaseDeferredDetail?.();
  await descriptionField();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Descripción' })).toBeNull());
  expect(tableReads(kind)).toHaveLength(readsBeforeOpen);
});

it.each<Kind>(['connectors', 'technicalconnections'])('abrir consulta el servidor y editar no relee el detalle ni crea cambios falsos (%s)', async kind => {
  open(kind);
  const description = await descriptionField();
  expect((description as HTMLTextAreaElement).value).toBe('Descripción leída');
  expect(detailReads(kind)).toHaveLength(1);
  const initialCalls = vi.mocked(api.raw).mock.calls.length;
  fireEvent.click(screen.getByRole('button', { name: /^Editar(?: \(E\))?$/ }));
  await screen.findByRole('button', { name: 'Guardar' });
  expect(description.matches(':disabled')).toBe(false);
  expect(detailReads(kind)).toHaveLength(1);
  expect(vi.mocked(api.raw).mock.calls.slice(initialCalls).filter(([url]) =>
    url.endsWith('/operationaldetail') || url.endsWith('/operationconfigurations') || url.endsWith('/governedstates'))).toEqual([]);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  await screen.findByRole('button', { name: /^Editar(?: \(E\))?$/ }, { timeout: 5000 });
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  expect(detailReads(kind)).toHaveLength(1);
  expect((screen.getByRole('textbox', { name: 'Descripción' }) as HTMLTextAreaElement).value).toBe('Descripción leída');
});

it('un evento de regla general conserva el selector, la versión original y la protección del borrador real', async () => {
  retentionGeneralMode = 'Keep';
  open('connectors'); await descriptionField();
  fireEvent.click(screen.getByText('Editar desde navegación'));
  await screen.findByRole('button', { name: 'Guardar' });
  fireEvent.click(screen.getByRole('tab', { name: 'Configuración' }));
  const select = await screen.findByRole('combobox', { name: 'Cuando termina la necesidad de acceso' });
  expect(await screen.findByText('Comportamiento heredado')).toBeTruthy();
  fireEvent.keyDown(select, { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: 'Conservar el vínculo con la Aplicación' }), { key: 'Enter' });
  expect(screen.queryByText('Comportamiento heredado')).toBeNull();
  retentionGeneralMode = 'Retire';
  remoteConnector = { ...remoteConnector, rowVersion: 'version-remota', description: 'Cambio remoto' };
  await act(async () => { await reconcileGovernedOperationsDelta(client, { cursor: 1, changes: [
    { entityType: 'AccountRecipientRetentionPolicy', changeKind: 'ListComposition' },
  ] }); });
  await waitFor(() => expect(client.getQueryData(DOMAIN_QUERIES.connectors.keys.recipientRetentionDefaults))
    .toMatchObject({ mode: 'Retire' }));
  expect(screen.getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' }).textContent)
    .toBe('Conservar el vínculo con la Aplicación');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(writes('connectors')).toHaveLength(1));
  expect(JSON.parse(String(writes('connectors')[0][1]?.body))).toMatchObject({ rowVersion: 'version-ficha',
    recipientRetentionGeneralVersion: 'Retire:initial', changes: { configuration: { recipientRetentionMode: 'Keep' } } });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(false));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(screen.getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' }).textContent)
    .toBe('Conservar el vínculo con la Aplicación');
}, 15000);

it.each<Kind>(['connectors', 'technicalconnections'])('la edición externa conserva versión y borrador ante 409, protege el cierre y reabrir vuelve a leer (%s)', async kind => {
  open(kind);
  const description = await descriptionField();
  fireEvent.click(screen.getByText('Editar desde navegación'));
  await screen.findByRole('button', { name: 'Guardar' });
  expect(detailReads(kind)).toHaveLength(1);
  remoteConnector = { ...connector, rowVersion: 'version-remota', description: 'Cambio de otra sesión' };
  remoteConnection = { ...connection, rowVersion: 'version-remota', description: 'Cambio de otra sesión' };
  fireEvent.change(description, { target: { value: 'Mi borrador' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(writes(kind)).toHaveLength(1));
  expect(JSON.parse(String(writes(kind)[0][1]?.body))).toMatchObject({ rowVersion: 'version-ficha', changes: { description: 'Mi borrador' } });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(false));
  expect((description as HTMLTextAreaElement).value).toBe('Mi borrador');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((description as HTMLTextAreaElement).value).toBe('Mi borrador');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Descripción' })).toBeNull(), { timeout: 5000 });
  const readsBeforeReopen = detailReads(kind).length;
  fireEvent.click(screen.getByRole('button', { name: 'Reabrir ficha' }));
  await waitFor(() => expect((screen.getByRole('textbox', { name: 'Descripción' }) as HTMLTextAreaElement).value).toBe('Cambio de otra sesión'));
  expect(detailReads(kind)).toHaveLength(readsBeforeReopen + 1);
});

it.each(['descarta', 'guarda'] as const)('el conector ODBC protege el cambio de conexión al volver y luego %s', async action => {
  remoteConnection = { ...connection, type: 'GenericOdbc' };
  const secondId = '44444444-4444-4444-8444-444444444444';
  alternateConnection = { ...remoteConnection, id: secondId, name: 'Conexión alternativa' };
  remoteConnector = {
    ...connector, type: 'GenericOdbc',
    configurationJson: JSON.stringify({
      accountSource: 'Custom',
      lookupByNameCommandTemplate: 'SELECT Id, Nombre FROM Cuentas WHERE Nombre=@UserName',
      lookupByExternalIdCommandTemplate: 'SELECT Id, Nombre FROM Cuentas WHERE Id=@ExternalAccountId',
      mechanisms: [{
        id: '55555555-5555-4555-8555-555555555555',
        name: 'Permisos',
        kind: 'SqlCustomCommand',
        enabled: true,
        accessQuery: 'SELECT Cuenta, Id, Permiso FROM Permisos',
        scopedAccessQuery: 'SELECT Cuenta, Id, Permiso FROM Permisos WHERE Id IN ({{SATAxisExternalAccountIdParameters}})',
        operations: [
          { operationType: 'Query', executionMode: 'Automatic', commandTemplate: 'SELECT 1' },
          ...['Grant', 'Revoke', 'Verify', 'Rollback'].map(operationType => ({ operationType, executionMode: 'Unavailable' })),
        ],
      }],
    }),
  };
  const router = createMemoryRouter([
    { path: '/origen', element: <h1>Pantalla anterior</h1> },
    {
      path: '/connectors',
      element: <UnsavedChangesNavigationProvider>
        <ConnectorsPage />
        <SataxisDialogHost />
      </UnsavedChangesNavigationProvider>,
    },
  ], {
    initialEntries: ['/origen', { pathname: '/connectors', state: navigationState('connectors', 'view') }],
    initialIndex: 1,
  });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  await descriptionField();
  fireEvent.click(screen.getByRole('button', { name: /^Editar(?: \(E\))?$/ }));
  const selector = () => screen.getByRole('combobox', { name: 'Conexión Técnica' });
  await userEvent.setup().click(selector());
  fireEvent.click(await screen.findByRole('option', { name: /Conexión alternativa/ }));
  await waitFor(() => expect(selector().textContent).toContain('Conexión alternativa'));

  await act(async () => { await router.navigate(-1); });
  const stay = await screen.findByRole('button', { name: 'Seguir editando' });
  expect(screen.getAllByRole('button', { name: 'Descartar' })).toHaveLength(1);
  fireEvent.click(stay);
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(router.state.location.pathname).toBe('/connectors');
  expect(selector().textContent).toContain('Conexión alternativa');

  if (action === 'guarda') {
    acceptConnectorSave = true;
    fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
    const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Descripción' })).toBeNull());
    expect(JSON.parse(String(writes('connectors')[0][1]?.body))).toMatchObject({
      rowVersion: 'version-ficha',
      changes: { technicalConnectionId: secondId },
    });
  }

  await act(async () => { await router.navigate(-1); });
  if (action === 'descarta') fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await screen.findByRole('heading', { name: 'Pantalla anterior' });
  expect(screen.queryByRole('button', { name: 'Descartar' })).toBeNull();
});

it.each<Kind>(['connectors', 'technicalconnections'])('conserva el borrador y su versión cuando la fila deja la página (%s)', async kind => {
  open(kind);
  const description = await descriptionField();
  fireEvent.click(screen.getByText('Editar desde navegación'));
  await screen.findByRole('button', { name: 'Guardar' });
  fireEvent.change(description, { target: { value: 'Borrador fuera de página' } });
  omitTableRows = kind;
  const domain = kind === 'connectors' ? DOMAIN_QUERIES.connectors : DOMAIN_QUERIES.technicalConnections;
  await act(async () => { await client.invalidateQueries({ queryKey: domain.keys.table }); });
  expect((description as HTMLTextAreaElement).value).toBe('Borrador fuera de página');
  expect(detailReads(kind)).toHaveLength(1);
  expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Guardar' }).disabled).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(writes(kind)).toHaveLength(1));
  expect(JSON.parse(String(writes(kind)[0][1]?.body)).rowVersion).toBe('version-ficha');
  expect((description as HTMLTextAreaElement).value).toBe('Borrador fuera de página');
  expect(vi.mocked(api.raw).mock.calls.some(([url]) => url.includes('/operationallist') || url.endsWith('/governedstates'))).toBe(false);
  const scopedReads = vi.mocked(api.post).mock.calls.filter(([url]) => url.endsWith('/states'));
  expect(scopedReads.length).toBeGreaterThan(0);
  expect(scopedReads.every(([, ids]) => Array.isArray(ids) && ids.length <= 1)).toBe(true);
});

it('protege un borrador ODBC cuando sólo cambió la contraseña', async () => {
  remoteConnection = {
    ...connection, type: 'GenericOdbc',
    configuration: { username: 'cuenta técnica' },
    secretState: { configured: true, keys: ['odbcConnectionString', 'password'] },
  };
  open('technicalconnections');
  await descriptionField();
  fireEvent.click(screen.getByRole('button', { name: /^Editar(?: \(E\))?$/ }));
  fireEvent.click(screen.getByRole('tab', { name: 'Credenciales' }));
  const password = screen.getByLabelText('Contraseña') as HTMLInputElement;
  expect(password.value).toBe('');
  expect(password.type).toBe('password');
  expect(password.placeholder).toBe('********');
  const revealPassword = screen.getByRole<HTMLButtonElement>('button', { name: 'Ver contraseña' });
  expect(revealPassword.disabled).toBe(true);
  fireEvent.change(password, { target: { value: 'nuevo secreto de prueba' } });
  expect(revealPassword.disabled).toBe(false);
  fireEvent.click(revealPassword);
  expect(password.type).toBe('text');
  expect(screen.getByRole('button', { name: 'Ocultar contraseña' })).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(password.value).toBe('nuevo secreto de prueba');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByLabelText('Contraseña')).toBeNull());
});

it('muestra una sola cadena ODBC con su ejemplo y protege el borrador', async () => {
  remoteConnection = {
    ...connection, type: 'GenericOdbc',
    configuration: {
      odbcConnectionMode: 'Fields', odbcDriver: 'Mi controlador', odbcServer: 'equipo',
      odbcPort: '5432', odbcDatabase: 'aplicacion', username: 'cuenta técnica',
    },
    secretState: { keys: ['password'] },
  };
  open('technicalconnections');
  await descriptionField();
  fireEvent.click(screen.getByRole('button', { name: /^Editar(?: \(E\))?$/ }));
  fireEvent.click(screen.getByRole('tab', { name: /^Conexión$/ }));
  const chain = screen.getByLabelText('Cadena de conexión ODBC') as HTMLInputElement;
  expect(chain.placeholder).toBe('DSN=MiOrigen;UID={{username}};PWD={{password}};');
  expect(chain.value).toBe('');
  expect(screen.queryByLabelText('Configuración ODBC')).toBeNull();
  expect(screen.queryByLabelText('Controlador ODBC')).toBeNull();
  expect(screen.queryByLabelText('Servidor')).toBeNull();
  expect(screen.queryByLabelText('Autenticación ODBC')).toBeNull();
  fireEvent.change(chain, { target: { value: 'DSN=NuevoOrigen;' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(chain.value).toBe('DSN=NuevoOrigen;');
  fireEvent.click(screen.getByRole('tab', { name: 'Credenciales' }));
  expect(screen.queryByLabelText('Autenticación ODBC')).toBeNull();
  const username = screen.getByLabelText(/^Usuario técnico/) as HTMLInputElement;
  expect(within(username.closest('fieldset')!).queryByRole('combobox')).toBeNull();
  expect(username.value).toBe('cuenta técnica');
  expect(screen.getByLabelText('Contraseña')).not.toBeNull();
});
