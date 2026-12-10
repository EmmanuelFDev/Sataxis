// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { useReducer } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { api } from '@/services/api';
import { emptyDemoStatus, emptyProcessIdentities } from '../systemSettingsModel';
import { useSystemSettings } from './useSystemSettings';
import { SystemSettingsDialogs } from '../components/SystemSettingsDialogs';
import { SystemSettingsDemoSection } from '../components/SystemSettingsDemoSection';
import { SystemSettingsGovernanceSection } from '../components/SystemSettingsGovernanceSection';
import type { DemoDataStatus } from '../../configuration/configurationTypes';

const access = vi.hoisted(() => ({
  removed: new Set<string>(),
  permissions: ['Configuration.UpdateGeneral', 'Configuration.ManageGovernance', 'Configuration.ManageTestData',
    'Worker.Read', 'Worker.ReadSettings', 'Worker.UpdateSettings', 'Worker.Pause', 'Worker.Resume', 'Worker.ReloadSettings', 'Worker.RestartService'],
}));
vi.mock('@/features/auth/AuthContext', () => {
  const currentGrants = () => access.permissions.filter(key => !access.removed.has(key));
  return {
    useAuth: () => ({ currentSysUser: null }),
    useResourcePermission: (key: string) => currentGrants().includes(key),
    useGrantedResourcePermissions: currentGrants,
    useRefreshResourcePermissionsWhileEditing: () => async () => ({ resourcePermissionKeys: currentGrants() }),
  };
});
const notifications = vi.hoisted(() => ({ error: vi.fn() }));
vi.mock('@/shared/hooks/useToastNotification', () => ({ useToastNotification: () => ({
  notifyError: notifications.error, notifyInformation: vi.fn(), notifySuccess: vi.fn(),
}) }));
afterEach(() => { cleanup(); vi.restoreAllMocks(); access.removed.clear(); });

const governance = (value: string) => ({ value, requiredWritePermission: 'Configuration.ManageGovernance' });

const snapshot = {
  rowVersion: 'version-original', utc: '2026-11-06T12:00:00Z',
  settings: {
    SystemTimeZoneId: { value: 'Argentina Standard Time' },
    GovernanceOperationReasonMode: { value: 'Required' },
    AllowInternalUsers: { value: 'true' },
    TestSetting: { value: 'original', requiredWritePermission: 'Configuration.UpdateGeneral' },
  },
  worker: { threads: 1, pollIntervalSeconds: 20, lockMinutes: 5, paused: false, logLevel: 'Information', configVersion: 1,
    queues: [{ queueName: 'default', enabled: true, maxConcurrency: 1, priority: 1 }] },
  demo: emptyDemoStatus, processIdentities: emptyProcessIdentities,
};

it.each([true, false])('regla de vínculos protege el borrador y guarda una sola decisión de revisión (%s)', async review => {
  const key = 'AccountRecipientRetention.Mode';
  const initial = { ...snapshot, settings: { ...snapshot.settings, [key]: governance('Keep') } };
  let current = initial;
  vi.spyOn(api, 'raw').mockImplementation(async url => url === '/api/configuration' ? current : []);
  const post = vi.spyOn(api, 'post').mockImplementation(async () => {
    current = { ...initial, rowVersion: 'version-nueva', settings: { ...initial.settings, [key]: governance('Retire') } };
    return current;
  });
  const scroll = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  function Harness() {
    const settings = useSystemSettings();
    return <>
      <Link to="/salir">Salir</Link>
      {settings.snapshot && <SystemSettingsGovernanceSection value={settings.value} setValue={settings.setValue} />}
      <button disabled={settings.busyAction !== null || !settings.isDirty} onClick={() => void settings.saveAll()}>Guardar configuración</button>
      <SataxisDialogHost />
    </>;
  }
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><Harness /></UnsavedChangesNavigationProvider> },
    { path: '/salir', element: <p>Fuera de Configuración</p> },
  ], { initialEntries: ['/?section=governance'] });
  try {
    render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
    const select = await screen.findByRole('combobox', { name: 'Cuando termina la necesidad de acceso' });
    expect(screen.getByRole('button', { name: 'Guardar configuración' }).hasAttribute('disabled')).toBe(true);
    fireEvent.keyDown(select, { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'Retirar el vínculo con la Aplicación' }), { key: 'Enter' });
    const selection = () => screen.getByRole('combobox', { name: 'Cuando termina la necesidad de acceso' });
    await waitFor(() => expect(selection().textContent).toBe('Retirar el vínculo con la Aplicación'));
    fireEvent.click(screen.getByRole('link', { name: 'Salir' }));
    const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
    fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
    expect(selection().textContent).toBe('Retirar el vínculo con la Aplicación');
    fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
    let dialog = await screen.findByRole('dialog', { name: 'Revisar vínculos existentes' });
    fireEvent.keyDown(dialog, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Revisar vínculos existentes' })).toBeNull());
    await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar configuración' }).hasAttribute('disabled')).toBe(false));
    expect(post).not.toHaveBeenCalled();
    expect(selection().textContent).toBe('Retirar el vínculo con la Aplicación');
    fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
    dialog = await screen.findByRole('dialog', { name: 'Revisar vínculos existentes' });
    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: review ? 'Review' : 'Save' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(post).toHaveBeenCalledExactlyOnceWith('/api/configuration/settings/update', {
      rowVersion: initial.rowVersion, values: { [key]: 'Retire' }, reviewExistingRecipients: review,
    }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar configuración' }).hasAttribute('disabled')).toBe(true));
    fireEvent.click(screen.getByRole('link', { name: 'Salir' }));
    await screen.findByText('Fuera de Configuración');
  } finally {
    client.clear();
    if (scroll) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', scroll);
    else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
  }
}, 15000);

function SettingsHarness() {
  const settings = useSystemSettings();
  const [, refreshHarness] = useReducer(value => value + 1, 0);
  if (!settings.snapshot) return <span>Cargando</span>;
  return <>
    <span>{settings.value('TestSetting')}</span>
    <button onClick={() => settings.setValue('TestSetting', 'modificado')}>Modificar</button>
    <button onClick={refreshHarness}>Actualizar permisos de prueba</button>
    <button onClick={() => void settings.saveAll()}>Guardar configuración</button>
    <button onClick={() => void settings.runWorkerAction('pause')}>Pausar</button>
    <button onClick={() => void settings.runWorkerAction('reload')}>Recargar</button>
    <button onClick={() => void settings.runDemoAction('load')}>Cargar set</button>
    <button onClick={settings.requestDemoRemoval}>Retirar set</button>
    <SystemSettingsDialogs controller={settings} />
    <SataxisDialogHost />
  </>;
}

it('protege la elección de respaldo al salir de Configuración y guarda con la versión original', async () => {
  const primary = 'LogicalAccountResolution.PrimaryRecipient';
  const fallback = 'LogicalAccountResolution.FallbackRecipient';
  const action = 'LogicalAccountResolution.UnattendedAction';
  const linkMode = 'LogicalAccountResolution.ExistingAccountLinkMode';
  const user = { id: '11111111-1111-1111-1111-111111111111', username: 'responsable.prueba', personName: 'María Pérez', eligible: true };
  const explicitUser = `User:${user.id}`;
  const initial = { ...snapshot, settings: { ...snapshot.settings,
    [primary]: governance('ApplicationTechnicalOwner'), [fallback]: governance('PlatformTechnicalOwner'),
    [action]: governance('AssignIncident'), [linkMode]: governance('Automatic'),
  } };
  let saved = initial;
  vi.spyOn(api, 'raw').mockImplementation(async url => {
    if (url === '/api/configuration') return saved;
    if (url.startsWith('/api/accessdeviations/recipientusers?'))
      return { users: { items: [user], total: 1, page: 1, pageSize: 30 }, selected: user };
    return [];
  });
  const post = vi.spyOn(api, 'post').mockImplementation(async () => {
    saved = { ...initial, utc: '2026-11-06T12:01:00Z', rowVersion: 'version-nueva',
      settings: { ...initial.settings, [fallback]: governance(explicitUser), [action]: governance('AttemptAutomatic'), [linkMode]: governance('Explicit') } };
    return saved;
  });
  const scrollIntoView = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('IntersectionObserver', class { observe() {} disconnect() {} });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  function GovernanceHarness() {
    const settings = useSystemSettings();
    return <>
      <Link to="/salir">Salir de Configuración</Link>
      {settings.activeSection === 'governance' && settings.snapshot &&
        <SystemSettingsGovernanceSection value={settings.value} setValue={settings.setValue} />}
      <button disabled={settings.busyAction !== null} onClick={() => void settings.saveAll()}>Guardar configuración</button>
      <SataxisDialogHost />
    </>;
  }
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><GovernanceHarness /></UnsavedChangesNavigationProvider> },
    { path: '/salir', element: <p>Fuera de Configuración</p> },
  ], { initialEntries: ['/?section=governance'] });
  try {
    render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
    const select = await screen.findByRole('combobox', { name: 'Destinatario de respaldo' });
    expect(select.textContent).toBe('Responsable técnico de la Plataforma');
    fireEvent.keyDown(select, { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'Usuario específico' }), { key: 'Enter' });
    const selectedBackup = () => screen.getByRole('combobox', { name: 'Destinatario de respaldo' }).textContent;
    await waitFor(() => expect(selectedBackup()).toBe('Usuario específico'));
    const selectedUser = () => screen.getByRole('combobox', { name: 'Destinatario de respaldo (Usuario)' });
    fireEvent.keyDown(selectedUser(), { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'responsable.prueba · María Pérez' }), { key: 'Enter' });
    await waitFor(() => expect(selectedUser().textContent).toBe('responsable.prueba · María Pérez'));
    const selectedAction = () => screen.getByRole('combobox', { name: 'Cuando falta una Cuenta y no hay usuario' });
    expect(selectedAction().textContent).toBe('Derivar a una incidencia');
    fireEvent.keyDown(selectedAction(), { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'Preparar Cuenta lógica automáticamente' }), { key: 'Enter' });
    await waitFor(() => expect(selectedAction().textContent).toBe('Preparar Cuenta lógica automáticamente'));

    const selectedLinkMode = () => screen.getByRole('combobox', { name: 'Vinculación de una Cuenta existente' });
    expect(selectedLinkMode().textContent).toBe('Automática cuando existe una única candidata compatible');
    fireEvent.keyDown(selectedLinkMode(), { key: 'ArrowDown' });
    fireEvent.keyDown(await screen.findByRole('option', { name: 'Requiere resolución explícita' }), { key: 'Enter' });
    await waitFor(() => expect(selectedLinkMode().textContent).toBe('Requiere resolución explícita'));

    const link = screen.getByRole('link', { name: 'Salir de Configuración' });
    fireEvent.click(link);
    const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
    expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
    fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
    expect(selectedBackup()).toBe('Usuario específico');
    expect(selectedUser().textContent).toBe('responsable.prueba · María Pérez');
    expect(selectedAction().textContent).toBe('Preparar Cuenta lógica automáticamente');
    fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
    const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(post).toHaveBeenCalledExactlyOnceWith('/api/configuration/settings/update', {
      rowVersion: initial.rowVersion, values: { [fallback]: explicitUser, [action]: 'AttemptAutomatic', [linkMode]: 'Explicit' },
    }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar configuración' })).toHaveProperty('disabled', false));
    fireEvent.click(link);
    await screen.findByText('Fuera de Configuración');
    expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  } finally {
    client.clear();
    vi.unstubAllGlobals();
    if (scrollIntoView) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', scrollIntoView);
    else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
  }
}, 15000);

it('confirma la configuración sin pedir Motivo y conserva el borrador si falla el guardado', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue(snapshot);
  const post = vi.spyOn(api, 'post').mockRejectedValueOnce(new Error('Conflicto de prueba')).mockResolvedValue(snapshot);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <SettingsHarness />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  await screen.findByText('original');
  fireEvent.click(screen.getByRole('button', { name: 'Modificar' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
  expect(notifications.error).not.toHaveBeenCalled();
  let dialog: HTMLElement;
  try { dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' }); }
  catch (error) { throw new Error(`No se abrió la confirmación: ${notifications.error.mock.calls.map(call => String(call[0])).join('; ')}`, { cause: error }); }
  expect(within(dialog).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
  expect(screen.getByText('modificado')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
  dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect(within(dialog).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(post).toHaveBeenCalledTimes(2));
  expect(post.mock.calls[1][1]).toEqual(expect.objectContaining({ rowVersion: 'version-original' }));
  expect(post.mock.calls[1][1]).not.toHaveProperty('comment');
  client.clear();
});

it('comprueba los permisos después de confirmar y permite guardar el mismo borrador al restituirlos', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue(snapshot);
  const post = vi.spyOn(api, 'post').mockResolvedValue(snapshot);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <SettingsHarness />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  await screen.findByText('original');
  fireEvent.click(screen.getByRole('button', { name: 'Modificar' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  access.removed.add('Configuration.UpdateGeneral');
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Confirmar cambios' })).toBeNull());
  expect(post).not.toHaveBeenCalled();
  expect(screen.getByText('modificado')).toBeTruthy();

  access.removed.delete('Configuration.UpdateGeneral');
  fireEvent.click(screen.getByRole('button', { name: 'Actualizar permisos de prueba' }));
  fireEvent.click(screen.getByRole('button', { name: 'Guardar configuración' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(post).toHaveBeenCalledWith('/api/configuration/settings/update', {
    rowVersion: 'version-original', values: { TestSetting: 'modificado' },
  }));
  client.clear();
});

it('mantiene separado el Motivo de cada acción del Worker al volver', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue(snapshot);
  const post = vi.spyOn(api, 'post').mockResolvedValue({});
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <SettingsHarness />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  await screen.findByText('original');
  fireEvent.click(screen.getByRole('button', { name: 'Pausar' }));
  let dialog = await screen.findByRole('dialog', { name: 'Pausar procesamiento' });
  fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Revisión del procesamiento' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Volver' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Pausar procesamiento' })).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Recargar' }));
  dialog = await screen.findByRole('dialog', { name: 'Recargar configuración' });
  expect((within(dialog).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Volver' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Recargar configuración' })).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Pausar' }));
  dialog = await screen.findByRole('dialog', { name: 'Pausar procesamiento' });
  expect((within(dialog).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Revisión del procesamiento');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Pausar procesamiento' }));
  await waitFor(() => expect(post).toHaveBeenCalledWith('/api/executionqueue/control/pause', { comment: 'Revisión del procesamiento' }));
  client.clear();
});

it('confirma la carga del set sin pedir Motivo', async () => {
  vi.spyOn(api, 'raw').mockResolvedValue(snapshot);
  const post = vi.spyOn(api, 'post').mockResolvedValue({ ...emptyDemoStatus, setName: 'Default' });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <SettingsHarness />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  await screen.findByText('original');
  fireEvent.click(screen.getByRole('button', { name: 'Cargar set' }));
  const dialog = await screen.findByRole('dialog', { name: 'Cargar set de prueba' });
  expect(within(dialog).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Cargar' }));
  await waitFor(() => expect(post).toHaveBeenCalledWith('/api/configuration/demo/load',
    expect.not.objectContaining({ comment: expect.anything() })));
  client.clear();
});

it('conserva el set durante el retiro confirmado y habilita otra selección al finalizar', async () => {
  const sets = [
    { identifier: 'default', name: 'Default', description: '', isDefault: true },
    { identifier: 'Demo', name: 'Demo', description: '', isDefault: false },
  ];
  const loaded: DemoDataStatus = {
    ...emptyDemoStatus, setIdentifier: 'Demo', setName: 'Demo', isLoaded: true,
    isActive: true, hasManagedRecords: true, status: 'Loaded', totalRecords: 1,
  };
  let demo = loaded;
  vi.spyOn(api, 'raw').mockImplementation(async (url) => url === '/api/configuration/demo/sets'
    ? sets : { ...snapshot, demo });
  const post = vi.spyOn(api, 'post').mockImplementation(async () => {
    demo = { ...loaded, status: 'Loading', operationStatus: 'Queued' };
    return demo;
  });

  function DataSetsHarness() {
    const settings = useSystemSettings();
    if (!settings.snapshot) return <span>Cargando</span>;
    return <>
      <SystemSettingsDemoSection demo={settings.demo} busyAction={settings.busyAction}
        importsQueueEnabled={settings.importsQueueEnabled} runDemoAction={settings.runDemoAction}
        onOpenWorkerSettings={settings.openWorkerSettings} onRequestRemove={settings.requestDemoRemoval}
        sets={settings.testDataSetsQuery.data ?? []} setsLoading={settings.testDataSetsQuery.isFetching}
        setsError={settings.testDataSetsQuery.error} selectedSetIdentifier={settings.selectedTestDataSetIdentifier}
        onSelectSet={settings.selectTestDataSet} />
      <SystemSettingsDialogs controller={settings} />
      <SataxisDialogHost />
    </>;
  }

  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
    <DataSetsHarness />
  </UnsavedChangesNavigationProvider> }], { initialEntries: ['/?section=demo'] });
  const view = render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  try {
    const selectorOptions = { name: 'Set de datos de prueba' };
    const selector = () => screen.getByRole<HTMLButtonElement>('combobox', selectorOptions);
    const remove = await screen.findByRole('switch', { name: 'Retirar datos de prueba' });
    expect(screen.getByText('Demo')).toBeTruthy();
    expect(screen.queryByRole('combobox', selectorOptions)).toBeNull();

    fireEvent.click(remove);
    let dialog = await screen.findByRole('dialog', { name: 'Retirar set «Demo»' });
    const confirm = () => within(dialog).getByRole<HTMLButtonElement>('button', { name: 'Retirar datos de prueba' });
    expect(confirm().disabled).toBe(false);
    expect(within(dialog).queryByRole('textbox')).toBeNull();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
    await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Retirar set «Demo»' })).toBeNull());
    expect(post).not.toHaveBeenCalled();

    fireEvent.click(remove);
    dialog = await screen.findByRole('dialog', { name: 'Retirar set «Demo»' });
    fireEvent.click(confirm());
    await screen.findByText('Procesando datos de prueba');
    expect(post).toHaveBeenCalledExactlyOnceWith('/api/configuration/demo/remove', {
      setIdentifier: 'Demo',
    });
    expect(screen.queryByRole('combobox', selectorOptions)).toBeNull();
    expect(screen.getByText('Demo')).toBeTruthy();
    expect(screen.getByRole<HTMLInputElement>('switch', { name: 'Retirar datos de prueba' }).disabled).toBe(true);

    demo = { ...emptyDemoStatus, setIdentifier: 'Demo', setName: 'Demo', status: 'Loading', operationStatus: 'Running' };
    await act(() => client.refetchQueries({ queryKey: ['enterprise-configuration'] }));
    const runningSelector = await screen.findByRole<HTMLButtonElement>('combobox', selectorOptions);
    expect(runningSelector.disabled).toBe(true);
    expect(runningSelector.textContent).toContain('Demo');

    demo = emptyDemoStatus;
    await waitFor(() => expect(selector().disabled).toBe(false), { timeout: 4_000 });
    expect(selector().textContent).toContain('Default');
    expect(screen.queryByRole('switch', { name: 'Retirar datos de prueba' })).toBeNull();
    expect(screen.getByRole('switch', { name: 'Cargar datos de prueba' })).toBeTruthy();
  } finally {
    view.unmount();
    client.clear();
  }
});
