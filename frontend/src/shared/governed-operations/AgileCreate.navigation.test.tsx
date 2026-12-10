// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { AgileRoleCreate } from '@/features/agile-governance/roles/components/AgileRoleCreate';
import { AgileRoleConfigurationForm } from '@/features/agile-governance/role-configurations/components/AgileRoleConfigurationForm';
import { useAgileRoleConfigurationCreateForm, useAgileRoleConfigurationUpdateForm } from '@/features/agile-governance/role-configurations/hooks/useAgileRoleConfigurationForm';
import { EMPTY_AGILE_ROLE_CONFIGURATION_FORM } from '@/features/agile-governance/role-configurations/domain/agileRoleConfiguration.mappers';
import type { AgileRoleConfigurationRecord } from '@/features/agile-governance/role-configurations/domain/agileRoleConfiguration.types';
import type { AgileRoleDetail } from '@/features/agile-governance/roles/domain/agileRole.types';
import * as roles from '@/features/agile-governance/roles/api/agileRolesRepository';
import * as configurations from '@/features/agile-governance/role-configurations/api/agileRoleConfigurationsRepository';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { CreateDetailPanel } from '@/shared/ui/SplitLayout/CreateDetailPanel';
import { EditableDetailPanel } from '@/shared/ui/SplitLayout/EditableDetailPanel';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { mapTechnicalAccessItemFromWire, technicalAccessCatalogItemWireSchema } from '@/features/catalog/technicalAccessTypes';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
const initialGrants = ['AgileRole.Read', 'AgileRole.Create', 'AgileRole.AssignStructureRole', 'AgileTribe.Read'];
const grants = [...initialGrants];
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useAuth: () => ({ currentSysUser: null }),
  useGrantedResourcePermissions: () => grants,
  useResourcePermission: (key: string) => grants.includes(key),
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Immediate', requiredApprovalCount: 0,
    operationReasonMode: 'Required', operationReasonRequiredByApproval: false,
    isReady: true, isLoading: false, error: null }),
}));

const role: AgileRoleDetail = { id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version', code: 'ROL_QA',
  name: 'Rol QA', description: '', status: 'Activo', validFrom: null, validTo: null, assignmentCount: 0,
  technicalRoles: [], technicalPermissions: [], governedOperations: [], pendingOperations: [] };
const structure = { id: '22222222-2222-4222-8222-222222222222', code: 'TRIBE_QA', name: 'Tribe QA' };
const initialConfiguration = { ...EMPTY_AGILE_ROLE_CONFIGURATION_FORM, structure, agileRole: role };
const configuration: AgileRoleConfigurationRecord = { id: '33333333-3333-4333-8333-333333333333', rowVersion: 'version',
  agileRoleId: role.id, agileRoleCode: role.code, agileRoleName: role.name, structureType: 'Tribe',
  structureId: structure.id, structureName: structure.name, validFrom: null, validTo: null, status: 'Activo',
  technicalRoleCount: 0, technicalPermissionCount: 0, technicalRoleIds: [], technicalPermissionIds: [], assignedPeople: 0, governedOperations: [], pendingOperations: [] };
type Kind = 'role' | 'configuration';
let client: ReturnType<typeof createSataxisQueryClient>;

// Mismo formulario y hook del modal contextual, con su pareja inicial ya seleccionada.
function ConfigurationCreate({ onCreated }: { onCreated: () => void }) {
  const form = useAgileRoleConfigurationCreateForm(onCreated, initialConfiguration);
  return <CreateDetailPanel onSave={form.handleSave} isSaving={form.isSaving}>
    <AgileRoleConfigurationForm values={form.formData} setValues={form.setFormData}
      isEditing isCreate errors={form.fieldErrors} />
  </CreateDetailPanel>;
}

function Harness({ kind }: { kind: Kind }) {
  const manager = useModalManager('create');
  const close = () => { void manager.closeModal(); };
  return <><button onClick={close}>Cerrar alta</button>
    {manager.isOpen ? <SplitLayout rows={[]} columns={[]} getRowId={row => row.id} manager={manager}
      layoutMode="split" createSlot={() => kind === 'role'
        ? <AgileRoleCreate onCreated={close} onCancel={close} />
        : <ConfigurationCreate onCreated={close} />} /> : <p>Alta cerrada</p>}
    <SataxisDialogHost />
  </>;
}

beforeEach(() => {
  grants.splice(0, grants.length, ...initialGrants);
  client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  vi.spyOn(api, 'list').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  vi.spyOn(roles, 'createAgileRole').mockResolvedValue(role);
  vi.spyOn(configurations, 'createAgileRoleConfiguration').mockResolvedValue(configuration);
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query,
    addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn() }));
});

const technicalRole = mapTechnicalAccessItemFromWire(technicalAccessCatalogItemWireSchema.parse({
  id: '44444444-4444-4444-8444-444444444444', code: 'TEC', name: 'Rol técnico de prueba', kind: 'TechnicalRole',
}));
const baseline = { ...configuration, technicalRoles: [], technicalPermissions: [] };

function ConfigurationPermissionProbe({ creating }: { creating: boolean }) {
  const createForm = useAgileRoleConfigurationCreateForm(undefined, initialConfiguration);
  const editForm = useAgileRoleConfigurationUpdateForm(baseline, { isEditing: !creating });
  const form = creating ? createForm : editForm;
  const body = <>
    <label>Desde<input value={form.formData.validity.validFrom} onChange={event => form.setFormData(previous => ({
      ...previous, validity: { ...previous.validity, validFrom: event.target.value },
    }))} /></label>
    <label>Composición<input type="checkbox" checked={form.formData.technicalRoles.length > 0}
      onChange={event => form.setFormData(previous => ({ ...previous, technicalRoles: event.target.checked ? [technicalRole] : [] }))} /></label>
  </>;
  return <>
    {creating ? <CreateDetailPanel onSave={createForm.handleSave} savePermissionDenied={createForm.savePermissionDenied}>{body}</CreateDetailPanel>
      : <EditableDetailPanel item={baseline} isEditing onSave={() => editForm.handleSave()} savePermissionDenied={editForm.savePermissionDenied}>
        {() => body}
      </EditableDetailPanel>}
    <SataxisDialogHost />
  </>;
}

it.each([true, false])('retira el envío de la configuración si se revoca su composición técnica (alta=%s)', async creating => {
  grants.push('AgileRole.UpdateStructureRoleValidity', 'AgileRole.ChangeTechnicalComposition');
  const patch = vi.spyOn(configurations, 'patchAgileRoleConfiguration').mockResolvedValue({
    ...configuration, technicalRoleIds: [technicalRole.id], technicalRoleCount: 1,
  });
  const start = '2026-12-10T12:00:00Z';
  const tree = () => <MemoryRouter><QueryClientProvider client={client}>
    <ConfigurationPermissionProbe creating={creating} />
  </QueryClientProvider></MemoryRouter>;
  const view = render(tree());
  fireEvent.change(screen.getByLabelText('Desde'), { target: { value: start } });
  fireEvent.click(screen.getByLabelText('Composición'));
  const buttonName = creating ? 'Crear' : 'Guardar cambios';
  const dialogName = creating ? /Confirmar alta/ : /Confirmar cambios/;
  fireEvent.click(screen.getByRole('button', { name: buttonName }));
  const first = await screen.findByRole('dialog', { name: dialogName });
  const writeInDialog = creating ? 'Crear' : 'Guardar';
  fireEvent.change(within(first).getByRole('textbox'), { target: { value: 'Cambio revisado' } });

  grants.pop();
  view.rerender(tree());
  fireEvent.click(within(first).getByRole('button', { name: writeInDialog }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: dialogName })).toBeNull());
  expect(screen.queryByRole('button', { name: buttonName })).toBeNull();
  expect(configurations.createAgileRoleConfiguration).not.toHaveBeenCalled();
  expect(patch).not.toHaveBeenCalled();
  expect(screen.getByLabelText('Desde')).toHaveProperty('value', start);
  expect(screen.getByLabelText('Composición')).toHaveProperty('checked', true);

  grants.push('AgileRole.ChangeTechnicalComposition');
  view.rerender(tree());
  fireEvent.click(screen.getByRole('button', { name: buttonName }));
  const confirmation = await screen.findByRole('dialog', { name: dialogName });
  expect(within(confirmation).getByRole('textbox')).toHaveProperty('value', 'Cambio revisado');
  fireEvent.click(within(confirmation).getByRole('button', { name: writeInDialog }));
  if (creating) await waitFor(() => expect(vi.mocked(configurations.createAgileRoleConfiguration).mock.calls[0]?.[0])
    .toEqual(expect.objectContaining({ validFrom: start, technicalRoleIds: [technicalRole.id], reason: 'Cambio revisado' })));
  else await waitFor(() => expect(patch).toHaveBeenCalledWith(configuration.id, {
    rowVersion: configuration.rowVersion,
    changes: { validFrom: start, technicalRoleIds: [technicalRole.id] }, operationReason: 'Cambio revisado',
  }));
});
afterEach(() => { cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function open(kind: Kind) {
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind={kind} /></QueryClientProvider></MemoryRouter>);
  if (kind === 'role') {
    fireEvent.change(screen.getByRole('textbox', { name: /^Código/ }), { target: { value: role.code } });
    fireEvent.change(screen.getByRole('textbox', { name: /^Nombre/ }), { target: { value: role.name } });
  }
}

async function save() {
  fireEvent.click(screen.getByRole('button', { name: /^Crear$/ }));
  const reason = await screen.findByRole('dialog', { name: /Confirmar alta/ });
  fireEvent.change(within(reason).getByRole('textbox'), { target: { value: 'Motivo QA conservado' } });
  fireEvent.click(within(reason).getByRole('button', { name: /^Crear$/ }));
}

it.each<Kind>(['role', 'configuration'])('cierra el alta guardada sin confirmar descarte (%s)', async kind => {
  open(kind); await save();
  expect(await screen.findByText('Alta cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  const request = kind === 'role' ? vi.mocked(roles.createAgileRole).mock.calls[0][0]
    : vi.mocked(configurations.createAgileRoleConfiguration).mock.calls[0][0];
  expect(request.reason).toBe('Motivo QA conservado');
});

it.each<Kind>(['role', 'configuration'])('un error conserva el alta y su protección; reintentar permite cerrarla (%s)', async kind => {
  if (kind === 'role') vi.mocked(roles.createAgileRole).mockRejectedValueOnce(new Error('Alta rechazada por prueba.'));
  else vi.mocked(configurations.createAgileRoleConfiguration).mockRejectedValueOnce(new Error('Alta rechazada por prueba.'));
  open(kind); await save();
  await waitFor(() => expect(screen.getByRole('button', { name: /^Crear$/ }).hasAttribute('disabled')).toBe(false));
  expect(screen.queryByText('Alta cerrada')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar alta' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(screen.queryByText('Alta cerrada')).toBeNull();
  if (kind === 'role') expect(screen.getByDisplayValue(role.name)).toBeTruthy();
  await save();
  expect(await screen.findByText('Alta cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('bloquea el cierre durante el guardado y lo permite sólo al confirmar el servidor', async () => {
  let release: () => void = () => {};
  vi.mocked(roles.createAgileRole).mockImplementation(async () => {
    await new Promise<void>(resolve => { release = resolve; }); return role;
  });
  open('role'); await save();
  await waitFor(() => expect(roles.createAgileRole).toHaveBeenCalledOnce());
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar alta' }));
  expect(screen.queryByText('Alta cerrada')).toBeNull();
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  await act(async () => { release(); });
  expect(await screen.findByText('Alta cerrada')).toBeTruthy();
});

it('descartar un alta modificada cancela la salida al rechazar y cierra al aceptar', async () => {
  open('role');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar alta' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(screen.getByDisplayValue(role.name)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar alta' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Alta cerrada')).toBeTruthy();
  expect(roles.createAgileRole).not.toHaveBeenCalled();
});
