// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { Toaster, toast } from 'sonner';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { SysGroupEdit } from '@/features/sysgroups/components/SysGroupEdit';
import { SysUserEdit } from '@/features/sysusers/components/SysUserEdit';
import * as groups from '@/features/sysgroups/api/sysGroupsRepository';
import * as users from '@/features/sysusers/api/sysUsersRepository';
import type { SysGroup, SysGroupRoleState } from '@/features/sysgroups/sysGroupTypes';
import type { SysUser } from '@/features/sysusers/domain/sysUserTypes';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { governedOperationSummarySchema, type GovernedOperationSummary } from './governedOperationSchema';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: null }) }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, mode: 'Immediate', requiredApprovalCount: 0,
    operationReasonMode: 'Optional', operationReasonRequiredByApproval: false, isLoading: false, error: null }),
}));

type EditorKind = 'group' | 'user';
const group: SysGroup = {
  id: '11111111-1111-4111-8111-111111111111', rowVersion: 'version-original',
  code: 'GRUPO_QA', name: 'Grupo original', description: 'Descripción original',
  groupSource: 'Internal', externalAccountName: '', isActive: true,
  isSystemGroup: false, deletionPending: false, deletionTaskId: null, governedOperations: [],
  sysRoleIds: [], sysUserIds: [], sysRoleCollectionVersion: 'roles-originales', sysUserCollectionVersion: 'usuarios-originales', assignedRoles: [], assignedUsers: [],
};
const user: SysUser = {
  id: '22222222-2222-4222-8222-222222222222', rowVersion: 'version-original',
  username: 'qa', email: 'qa@example.test', displayName: 'Usuario original', userType: 'Internal',
  isActive: true, personId: null, authenticationSource: 'Internal', isBootstrapUser: false,
  deletionPending: false, deletionTaskId: null, assignedRoles: [], governedOperations: [],
  assignedGroups: [], sysGroupIds: [], sysRoleIds: [], sysGroupCollectionVersion: 'grupos-originales', sysRoleCollectionVersion: 'roles-originales',
};
const role: SysGroupRoleState = {
  id: '33333333-3333-4333-8333-333333333333', code: 'ROL_QA', name: 'Rol seleccionado',
  description: '', isSystemRole: false, roleIsActive: true, assigned: false, isSystemAssignment: false,
};
let remoteGroup: SysGroup;
let remoteUser: SysUser;
let rolesVersion: string;
let client: ReturnType<typeof createSataxisQueryClient>;
const saved = vi.fn();

function pendingOperation(kind: EditorKind): GovernedOperationSummary {
  return governedOperationSummarySchema.parse({
    taskId: '44444444-4444-4444-8444-444444444444',
    entityType: kind === 'group' ? 'SysGroup' : 'SysUser', entityId: kind === 'group' ? group.id : user.id,
    operationType: 'Update', jobType: 'OperationalCatalogLifecycle', status: 'Queued',
    presentationState: 'Queued', summary: 'Modificación pendiente de otra sesión.',
    requestedAt: '2026-10-31T05:00:00Z', availableAt: '2026-10-31T05:00:00Z',
    isPending: true, isTerminal: false, applied: false, effectiveState: 'Pending',
    childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
  });
}

function Harness({ kind }: { kind: EditorKind }) {
  const item = kind === 'group' ? group : user;
  const manager = useModalManager<SysGroup | SysUser>('edit', item);
  const editor = () => kind === 'group'
    ? <SysGroupEdit id={group.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} onSaved={saved} />
    : <SysUserEdit id={user.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} onSaved={saved} />;
  return <>
    <button onClick={() => { void manager.closeModal(); }}>Cerrar ficha</button>
    <button onClick={() => { void manager.openViewById(item.id); }}>Consultar misma ficha</button>
    {manager.isOpen ? <SplitLayout<SysGroup | SysUser>
      rows={[item]} columns={[]} getRowId={row => row.id} manager={manager}
      layoutMode="split" createSlot={editor} editSlot={editor}
    /> : <p>Ficha cerrada</p>}
    <SataxisDialogHost /><Toaster />
  </>;
}

beforeEach(() => {
  remoteGroup = { ...group };
  remoteUser = { ...user };
  rolesVersion = 'roles-originales';
  client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  vi.spyOn(groups, 'getSysGroup').mockImplementation(async () => remoteGroup);
  vi.spyOn(groups, 'loadSysGroupRoles').mockImplementation(async () => ({ items: [role], collectionVersion: rolesVersion }));
  vi.spyOn(users, 'getSysUser').mockImplementation(async () => remoteUser);
  vi.spyOn(users, 'loadSysUserRoles').mockImplementation(async () => ({ items: [role], collectionVersion: rolesVersion }));
  vi.spyOn(users, 'loadSysUserGroups').mockResolvedValue({ items: [], collectionVersion: 'grupos-originales' });
  vi.spyOn(api, 'raw').mockRejectedValue(new Error('El registro cambió. Recargue los datos antes de guardar.'));
  vi.spyOn(api, 'list').mockResolvedValue({ items: [{ ...role, isActive: true }], total: 1, page: 1, pageSize: 40 });
  saved.mockReset();
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: false, media: query, addListener: vi.fn(), removeListener: vi.fn(),
    addEventListener: vi.fn(), removeEventListener: vi.fn(), dispatchEvent: vi.fn(),
  }));
});

afterEach(async () => {
  await act(async () => { toast.dismiss(); });
  cleanup(); client.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals();
});

it('una membresía pendiente se actualiza sin bloquear el Grupo ni reemplazar su borrador o versiones', async () => {
  open('group');
  await screen.findByRole('textbox', { name: 'Descripción' });
  fireEvent.change(field('group'), { target: { value: 'Borrador con tarea relacionada' } });
  const related = { ...pendingOperation('user'), blocksEntityOperations: false, elementTypeLabel: 'Usuario del Sistema', elementLabel: 'Usuario qa', actionLabel: 'Asignación' };
  remoteGroup = { ...remoteGroup, rowVersion: 'version-posterior', pendingOperations: [related], governedOperations: [] };
  rolesVersion = 'roles-posteriores';
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.item(group.id) }); });
  await screen.findByRole('button', { name: 'Ver 1 alerta relacionada' });
  expect((field('group') as HTMLInputElement).value).toBe('Borrador con tarea relacionada');
  expect(field('group').hasAttribute('disabled')).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(api.raw).toHaveBeenCalledTimes(1));
  expect(JSON.parse(String(vi.mocked(api.raw).mock.calls[0][1]?.body))).toMatchObject({ rowVersion: 'version-original', sysRoleCollectionVersion: 'roles-originales' });
  expect((field('group') as HTMLInputElement).value).toBe('Borrador con tarea relacionada');
  remoteGroup = { ...remoteGroup, pendingOperations: [] };
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.item(group.id) }); });
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Ver 1 alerta relacionada' })).toBeNull());
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect((field('group') as HTMLInputElement).value).toBe('Borrador con tarea relacionada');
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
});

it('recibir una tarea relacionada no convierte un Grupo limpio en un borrador modificado', async () => {
  open('group');
  await screen.findByRole('textbox', { name: 'Descripción' });
  remoteGroup = { ...remoteGroup, pendingOperations: [pendingOperation('user')] };
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.sysGroups.keys.item(group.id) }); });
  await screen.findByRole('button', { name: 'Ver 1 alerta relacionada' });
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
});

function open(kind: EditorKind) {
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind={kind} /></QueryClientProvider></MemoryRouter>);
}

function field(kind: EditorKind) {
  return screen.getByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
}

async function receive(kind: EditorKind, operations: GovernedOperationSummary[]) {
  rolesVersion = 'roles-posteriores';
  const queryKey = kind === 'group' ? DOMAIN_QUERIES.sysGroups.keys.item(group.id) : DOMAIN_QUERIES.sysUsers.keys.item(user.id);
  if (kind === 'group') remoteGroup = { ...remoteGroup, name: 'Grupo remoto', rowVersion: 'version-posterior', governedOperations: operations };
  else remoteUser = { ...remoteUser, displayName: 'Usuario remoto', rowVersion: 'version-posterior', governedOperations: operations };
  await act(async () => { await client.invalidateQueries({ queryKey }); });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(operations.length > 0));
}

it.each<EditorKind>(['group', 'user'])('conserva el borrador y las versiones ante una operación ajena, bloquea guardar y mantiene el conflicto (%s)', async kind => {
  open(kind);
  await screen.findByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
  fireEvent.change(field(kind), { target: { value: 'Borrador conservado' } });
  fireEvent.click(screen.getByRole('tab', { name: 'Roles' }));
  fireEvent.click(await screen.findByText(role.name));
  fireEvent.click(screen.getByRole('button', { name: /Agregar seleccionados/ }));
  await receive(kind, [pendingOperation(kind)]);
  const saveButton = screen.getByRole('button', { name: 'Guardar cambios' });
  expect(saveButton.hasAttribute('disabled')).toBe(true);
  const form = saveButton.closest('form');
  if (!form) throw new Error('La prueba necesita el formulario real del editor.');
  fireEvent.submit(form);
  expect(api.raw).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('tab', { name: 'Datos generales' }));
  expect((field(kind) as HTMLInputElement).value).toBe('Borrador conservado');
  expect(field(kind).hasAttribute('disabled')).toBe(true);
  expect(screen.queryByRole('dialog')).toBeNull();
  await receive(kind, []);
  expect(field(kind).hasAttribute('disabled')).toBe(false);
  expect((field(kind) as HTMLInputElement).value).toBe('Borrador conservado');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const confirmation = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.click(within(confirmation).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(api.raw).toHaveBeenCalledTimes(1));
  const request = vi.mocked(api.raw).mock.calls[0];
  expect(request[0]).toBe(`/api/${kind === 'group' ? 'sysgroups' : 'sysusers'}/${kind === 'group' ? group.id : user.id}`);
  expect(JSON.parse(String(request[1]?.body))).toMatchObject({ rowVersion: 'version-original', sysRoleCollectionVersion: 'roles-originales', sysRoleIds: [role.id] });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(false));
  expect((field(kind) as HTMLInputElement).value).toBe('Borrador conservado');
  expect(saved).not.toHaveBeenCalled();
});

it.each<EditorKind>(['group', 'user'])('conserva la protección real de cierre y una sola confirmación mientras está bloqueado (%s)', async kind => {
  open(kind);
  await screen.findByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
  fireEvent.change(field(kind), { target: { value: 'No descartar sin preguntar' } });
  await receive(kind, [pendingOperation(kind)]);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect((field(kind) as HTMLInputElement).value).toBe('No descartar sin preguntar');
  expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect((field(kind) as HTMLInputElement).value).not.toBe('No descartar sin preguntar');
});

it.each<EditorKind>(['group', 'user'])('un formulario limpio no inventa cambios por recibir una operación remota (%s)', async kind => {
  open(kind);
  await screen.findByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
  await receive(kind, [pendingOperation(kind)]);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(screen.queryByRole('dialog')).toBeNull();
});

it.each<EditorKind>(['group', 'user'])('mantiene la excepción expresa de Consultar la misma ficha sin confirmación (%s)', async kind => {
  open(kind);
  await screen.findByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
  fireEvent.change(field(kind), { target: { value: 'Cambio provisional' } });
  fireEvent.click(screen.getByRole('button', { name: 'Consultar misma ficha' }));
  await waitFor(() => expect(field(kind).hasAttribute('disabled')).toBe(true));
  expect(screen.queryByRole('dialog')).toBeNull();
  // La excepción autoriza cambiar de modo, no obliga a reinicializar los campos.
  expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull();
  expect(saved).not.toHaveBeenCalled();
});

it.each<EditorKind>(['group', 'user'])('permite guardar después del desbloqueo y cerrar sin pedir descartar lo confirmado (%s)', async kind => {
  open(kind);
  await screen.findByRole('textbox', { name: kind === 'group' ? 'Descripción' : /Nombre visible/ });
  fireEvent.change(field(kind), { target: { value: 'Edición confirmada' } });
  await receive(kind, [pendingOperation(kind)]);
  await receive(kind, []);
  if (kind === 'group') remoteGroup = { ...remoteGroup, description: 'Edición confirmada', rowVersion: 'version-guardada' };
  else remoteUser = { ...remoteUser, displayName: 'Edición confirmada', rowVersion: 'version-guardada' };
  vi.mocked(api.raw).mockResolvedValue(kind === 'group' ? remoteGroup : remoteUser);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  expect(await screen.findByText('Ficha cerrada')).toBeTruthy();
  expect(saved).toHaveBeenCalledTimes(1);
  expect(screen.queryByRole('dialog')).toBeNull();
});
