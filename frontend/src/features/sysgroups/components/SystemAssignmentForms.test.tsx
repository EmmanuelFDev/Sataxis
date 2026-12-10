// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { Toaster, toast } from 'sonner';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { SysUserCreate } from '@/features/sysusers/components/SysUserCreate';
import { SysUserEdit } from '@/features/sysusers/components/SysUserEdit';
import { SysRoleCreate } from '@/features/sysroles/components/SysRoleCreate';
import { SysRoleEdit } from '@/features/sysroles/components/SysRoleEdit';
import { SysGroupCreate } from './SysGroupCreate';
import { SysGroupEdit } from './SysGroupEdit';
import * as users from '@/features/sysusers/api/sysUsersRepository';
import * as groups from '../api/sysGroupsRepository';
import * as roles from '@/features/sysroles/api/sysRolesRepository';
import type { SysUser } from '@/features/sysusers/domain/sysUserTypes';
import type { SysGroup } from '../sysGroupTypes';
import type { SysRoleRow } from '@/features/sysroles/sysRolesModel';
import { api } from '@/services/api';
import { createSataxisQueryClient } from '@/shared/query/queryClient';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';

vi.mock('@/shared/hooks/useMediaQuery', () => ({ useMediaQuery: () => false }));
vi.mock('@/features/auth/AuthContext', () => ({
  useAuth: () => ({ currentSysUser: { roles: ['SUPER_ADMIN'] }, loading: false, sessionExpired: false }),
  useGrantedResourcePermissions: () => ['SysUser.Read', 'SysRole.Read', 'SysGroup.Read'],
  useResourcePermission: () => true,
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

type Kind = 'user' | 'group' | 'role';
type Item = SysUser | SysGroup | SysRoleRow;
const user: SysUser = {
  id: '11111111-1111-4111-8111-111111111111', username: 'usuario.qa', displayName: 'Usuario de prueba',
  email: 'qa@example.test', userType: 'Internal', authenticationSource: 'Internal', isActive: true, personId: null,
  rowVersion: 'usuario-original', isBootstrapUser: false, deletionPending: false, deletionTaskId: null,
  assignedRoles: [], assignedGroups: [], sysRoleIds: [], sysGroupIds: [], sysRoleCollectionVersion: 'roles-originales',
  sysGroupCollectionVersion: 'grupos-originales',
};
const group: SysGroup = {
  id: '22222222-2222-4222-8222-222222222222', code: 'GRUPO_QA', name: 'Grupo de prueba', description: '',
  groupSource: 'Internal', externalAccountName: '', isActive: true, rowVersion: 'grupo-original',
  isSystemGroup: false, deletionPending: false, deletionTaskId: null, sysRoleIds: [], sysUserIds: [],
  sysRoleCollectionVersion: 'roles-originales', sysUserCollectionVersion: 'usuarios-originales', assignedRoles: [], assignedUsers: [],
};
const role: SysRoleRow = {
  id: '33333333-3333-4333-8333-333333333333', code: 'ROL_QA', name: 'Rol de prueba', description: '', isActive: true,
  isSystemRole: false, sysMenuPermissionsJson: '{"version":1,"permissions":[]}', rowVersion: 'rol-original',
  deletionPending: false, deletionTaskId: null, directUserCount: 0, groupCount: 0,
  sysUserIds: [], sysGroupIds: [], sysUserCollectionVersion: 'usuarios-originales', sysGroupCollectionVersion: 'grupos-originales',
  assignedUsers: [], assignedGroups: [],
};
let client: ReturnType<typeof createSataxisQueryClient>;
const saved = vi.fn();

function Harness({ kind, create }: { kind: Kind; create: boolean }) {
  const item = kind === 'user' ? user : kind === 'group' ? group : role;
  const manager = useModalManager<Item>(create ? 'create' : 'edit', create ? null : item);
  const edit = () => kind === 'user'
    ? <SysUserEdit id={user.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} onSaved={saved} />
    : kind === 'group'
      ? <SysGroupEdit id={group.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} onSaved={saved} />
      : <SysRoleEdit id={role.id} isEditing={manager.isEditing} onIsEditingChange={manager.setIsEditing} onSaved={saved} />;
  const createForm = () => kind === 'user'
    ? <SysUserCreate onCreated={saved} onCancel={() => { void manager.closeModal(); }} />
    : kind === 'group'
      ? <SysGroupCreate onCreated={saved} onCancel={() => { void manager.closeModal(); }} />
      : <SysRoleCreate onCreated={saved} onCancel={() => { void manager.closeModal(); }} />;
  return <>
    <button onClick={() => { void manager.closeModal(); }}>Cerrar ficha</button>
    {manager.isOpen ? <SplitLayout<Item> rows={[item]} columns={[]} getRowId={row => row.id} manager={manager}
      layoutMode="split" createSlot={createForm} editSlot={edit} /> : <p>Ficha cerrada</p>}
    <SataxisDialogHost /><Toaster />
  </>;
}

beforeEach(() => {
  client = createSataxisQueryClient();
  client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, retry: false } });
  vi.spyOn(users, 'getSysUser').mockResolvedValue(user);
  vi.spyOn(groups, 'getSysGroup').mockResolvedValue(group);
  vi.spyOn(roles, 'getSysRole').mockResolvedValue(role);
  vi.spyOn(users, 'listSysUsers').mockResolvedValue({ items: [user], total: 1, page: 1, pageSize: 40 });
  vi.spyOn(groups, 'listSysGroups').mockResolvedValue({ items: [group], total: 1, page: 1, pageSize: 40 });
  vi.spyOn(roles, 'listSysRoles').mockResolvedValue({ items: [role], total: 1, page: 1, pageSize: 40 });
  vi.spyOn(api, 'create').mockResolvedValue(group);
  vi.spyOn(api, 'raw').mockRejectedValue(new Error('Conflicto de versión de prueba.'));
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

function open(kind: Kind, create = false) {
  render(<MemoryRouter><QueryClientProvider client={client}><Harness kind={kind} create={create} /></QueryClientProvider></MemoryRouter>);
}

it('aplica las opciones de Configuración rápida a la pestaña Menú', async () => {
  Object.assign(HTMLElement.prototype, { scrollIntoView: vi.fn() });
  open('role');
  fireEvent.click(await screen.findByRole('tab', { name: /^Menú$/ }));
  fireEvent.change(screen.getByPlaceholderText('Buscar opción de menú...'), { target: { value: 'Posiciones laborales' } });
  const presets = [
    ['Todos los permisos', 'Gestión completa'],
    ['Sólo lectura', 'Solo lectura'],
    ['Sin permisos', 'Sin acceso'],
  ];
  for (const [preset, summary] of presets) {
    const trigger = screen.getByRole('combobox', { name: 'Configuración rápida' });
    fireEvent.keyDown(trigger, { key: 'ArrowDown' });
    expect(await screen.findByRole('option', { name: 'Seleccionar configuración' })).toBeTruthy();
    fireEvent.click(await screen.findByRole('option', { name: preset }));
    expect(await screen.findByRole('button', { name: `Permisos de Posiciones laborales: ${summary}` })).toBeTruthy();
  }
}, 10_000);

async function transfer(tab: string, label: string) {
  fireEvent.click(screen.getByRole('tab', { name: tab }));
  fireEvent.click(await screen.findByText(label));
  fireEvent.click(screen.getByRole('button', { name: /Agregar seleccionados/ }));
}
const relations: [Kind, string, string][] = [
  ['user', 'Grupos', group.name], ['user', 'Roles', role.name],
  ['group', 'Usuarios', user.username], ['group', 'Roles', role.name],
  ['role', 'Usuarios', user.username], ['role', 'Grupos', group.name],
];

it.each(relations)('un clic marca sin asignar; transferir protege el borrador y permite rechazar o aceptar el descarte (%s/%s)', async (kind, tab, label) => {
  open(kind);
  await screen.findByRole('tab', { name: tab });
  fireEvent.click(screen.getByRole('tab', { name: tab }));
  fireEvent.click(await screen.findByText(label));
  expect(screen.queryByRole('button', { name: 'Actualizar' })).toBeNull();
  expect(api.raw).not.toHaveBeenCalled(); expect(api.create).not.toHaveBeenCalled();
  // Marcar no altera la definición ni instala la protección nativa.
  const cleanUnload = new Event('beforeunload', { cancelable: true });
  window.dispatchEvent(cleanUnload); expect(cleanUnload.defaultPrevented).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: /Agregar seleccionados/ }));
  const dirtyUnload = new Event('beforeunload', { cancelable: true });
  window.dispatchEvent(dirtyUnload); expect(dirtyUnload.defaultPrevented).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.getByText(label)).toBeTruthy();
  fireEvent.click(screen.getByRole('tab', { name: 'Datos generales' }));
  fireEvent.click(screen.getByRole('tab', { name: tab }));
  expect(screen.getByText(label)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await screen.findByText('Ficha cerrada');
  expect(api.raw).not.toHaveBeenCalled(); expect(api.create).not.toHaveBeenCalled();
});

it.each(relations)('ofrece reintento sólo ante un error y conserva las asignaciones (%s/%s)', async (kind, tab, label) => {
  open(kind);
  await screen.findByRole('tab', { name: tab });
  await transfer(tab, label);
  expect(screen.queryByRole('button', { name: 'Actualizar' })).toBeNull();
  const failed = new Error('Consulta temporalmente no disponible.');
  const key = tab === 'Usuarios' ? DOMAIN_QUERIES.sysUsers.keys.list
    : tab === 'Grupos' ? DOMAIN_QUERIES.sysGroups.keys.list : DOMAIN_QUERIES.sysRoles.keys.list;
  if (tab === 'Usuarios') vi.mocked(users.listSysUsers).mockRejectedValue(failed);
  else if (tab === 'Grupos') vi.mocked(groups.listSysGroups).mockRejectedValue(failed);
  else vi.mocked(roles.listSysRoles).mockRejectedValue(failed);
  await act(async () => { await client.invalidateQueries({ queryKey: key }); });
  const alert = await screen.findByRole('alert');
  expect(alert.textContent).toContain('Conservamos la selección.');
  expect(screen.getByText(label)).toBeTruthy();
  if (tab === 'Usuarios') vi.mocked(users.listSysUsers).mockResolvedValue({ items: [user], total: 1, page: 1, pageSize: 40 });
  else if (tab === 'Grupos') vi.mocked(groups.listSysGroups).mockResolvedValue({ items: [group], total: 1, page: 1, pageSize: 40 });
  else vi.mocked(roles.listSysRoles).mockResolvedValue({ items: [role], total: 1, page: 1, pageSize: 40 });
  fireEvent.click(within(alert).getByRole('button', { name: 'Actualizar' }));
  await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
  expect(screen.queryByRole('button', { name: 'Actualizar' })).toBeNull();
  expect(screen.getByText(label)).toBeTruthy();
  expect(api.raw).not.toHaveBeenCalled(); expect(api.create).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
});

it.each<Kind>(['group', 'role'])('el alta reúne las asignaciones en un único Guardar (%s)', async kind => {
  vi.mocked(api.create).mockResolvedValue(kind === 'group' ? group : role);
  open(kind, true);
  fireEvent.change(await screen.findByLabelText(/Código/), { target: { value: 'NUEVO' } });
  fireEvent.change(screen.getByLabelText(/Nombre/), { target: { value: 'Definición nueva' } });
  await transfer('Usuarios', user.username);
  await transfer(kind === 'group' ? 'Roles' : 'Grupos', kind === 'group' ? role.name : group.name);
  expect(api.create).not.toHaveBeenCalled(); expect(api.raw).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: kind === 'group' ? 'Crear grupo' : 'Crear rol' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar alta' })).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1));
  const payload = vi.mocked(api.create).mock.calls[0][1];
  expect(payload).toMatchObject({ code: 'NUEVO', name: 'Definición nueva', sysUserIds: [user.id],
    [kind === 'group' ? 'sysRoleIds' : 'sysGroupIds']: [kind === 'group' ? role.id : group.id] });
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog')).toBeNull();
});

it.each(relations)('volver a la selección original deja el formulario limpio (%s/%s)', async (kind, tab, label) => {
  open(kind);
  await screen.findByRole('tab', { name: tab });
  await transfer(tab, label);
  fireEvent.click(screen.getByText(label));
  fireEvent.click(screen.getByRole('button', { name: /Quitar seleccionados/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog')).toBeNull();
});

it('el alta de Usuario guarda Grupos y Roles con una sola solicitud', async () => {
  vi.mocked(api.create).mockResolvedValue(user);
  open('user', true);
  fireEvent.change(await screen.findByLabelText('Usuario'), { target: { value: 'usuario.nuevo' } });
  fireEvent.change(screen.getByLabelText(/Nombre visible/), { target: { value: 'Usuario nuevo' } });
  fireEvent.change(screen.getByLabelText(/Correo/), { target: { value: 'nuevo@example.test' } });
  fireEvent.click(screen.getByRole('tab', { name: 'Autenticación' }));
  fireEvent.change(screen.getByLabelText(/Nueva contraseña/), { target: { value: 'Contraseña-ficticia-QA-123' } });
  fireEvent.change(screen.getByLabelText(/Confirmar contraseña/), { target: { value: 'Contraseña-ficticia-QA-123' } });
  await transfer('Grupos', group.name); await transfer('Roles', role.name);
  expect(api.create).not.toHaveBeenCalled(); expect(api.raw).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Crear usuario' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar alta' })).getByRole('button', { name: 'Crear' }));
  await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1));
  expect(vi.mocked(api.create).mock.calls[0][1]).toMatchObject({ username: 'usuario.nuevo', sysGroupIds: [group.id], sysRoleIds: [role.id] });
  await screen.findByText('Ficha cerrada');
});

it.each<Kind>(['group', 'role'])('protege un alta modificada sólo en relaciones (%s)', async kind => {
  open(kind, true);
  await screen.findByRole('tab', { name: 'Usuarios' });
  await transfer('Usuarios', user.username);
  fireEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.getByText(user.username)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await screen.findByText('Ficha cerrada');
});

it.each<Kind>(['group', 'role'])('el error de guardado conserva relaciones y versiones originales tras refrescar (%s)', async kind => {
  open(kind);
  await screen.findByRole('tab', { name: 'Usuarios' });
  await transfer('Usuarios', user.username);
  const key = kind === 'group' ? DOMAIN_QUERIES.sysGroups.keys.item(group.id) : DOMAIN_QUERIES.sysRoles.keys.item(role.id);
  await act(async () => { client.setQueryData(key, kind === 'group'
    ? { ...group, rowVersion: 'remota', sysUserCollectionVersion: 'remota' }
    : { ...role, rowVersion: 'remota', sysUserCollectionVersion: 'remota' }); });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(api.raw).toHaveBeenCalledTimes(1));
  expect(JSON.parse(String(vi.mocked(api.raw).mock.calls[0][1]?.body))).toMatchObject({
    sysUserIds: [user.id], sysUserCollectionVersion: 'usuarios-originales', rowVersion: kind === 'group' ? 'grupo-original' : 'rol-original',
  });
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(false));
  expect(screen.getByText(user.username)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
});

it('conserva la etiqueta de una selección fuera de la primera página al reabrir el tab', async () => {
  const extra = { ...user, id: '44444444-4444-4444-8444-444444444444', username: 'usuario.fuera.de.pagina' };
  vi.mocked(users.listSysUsers).mockResolvedValueOnce({ items: [extra], total: 1, page: 1, pageSize: 40 })
    .mockResolvedValue({ items: [user], total: 1, page: 1, pageSize: 40 });
  open('group');
  await screen.findByRole('tab', { name: 'Usuarios' });
  await transfer('Usuarios', extra.username);
  fireEvent.click(screen.getByRole('tab', { name: 'Datos generales' }));
  fireEvent.click(screen.getByRole('tab', { name: 'Usuarios' }));
  await screen.findByText(user.username);
  expect(screen.getByText(extra.username)).toBeTruthy();
});

it('las membresías AD se muestran para consulta y no permiten transferencias', async () => {
  vi.mocked(groups.getSysGroup).mockResolvedValue({ ...group, groupSource: 'ActiveDirectory', externalAccountName: 'GRUPO_AD',
    sysUserIds: [user.id], assignedUsers: [{ id: user.id, username: user.username, displayName: user.displayName, email: user.email,
      isActive: true, isSystemAssignment: false, source: 'ActiveDirectory', canManage: false }] });
  open('group');
  await screen.findByRole('tab', { name: 'Usuarios' });
  fireEvent.click(screen.getByRole('tab', { name: 'Usuarios' }));
  await screen.findByText(user.username);
  expect(screen.getByRole('button', { name: /Agregar seleccionados/ }).hasAttribute('disabled')).toBe(true);
  expect(screen.getByRole('button', { name: /Quitar seleccionados/ }).hasAttribute('disabled')).toBe(true);
});

function assignInactive(kind: Kind, tab: string, protectedAssignment = false) {
  const assignedRole: SysGroup['assignedRoles'][number] = { id: role.id, code: role.code, name: role.name, description: role.description,
    isSystemRole: false, roleIsActive: false, assigned: true, isSystemAssignment: protectedAssignment };
  const assignedUser = { id: user.id, username: user.username, displayName: user.displayName, email: user.email,
    isActive: false, isSystemAssignment: protectedAssignment, source: 'Internal', canManage: !protectedAssignment };
  const assignedGroup = { id: group.id, code: group.code, name: group.name, description: group.description,
    groupSource: 'Internal', isActive: false, isSystemAssignment: protectedAssignment };
  vi.mocked(users.listSysUsers).mockResolvedValue({ items: [{ ...user, isActive: false }], total: 1, page: 1, pageSize: 40 });
  vi.mocked(groups.listSysGroups).mockResolvedValue({ items: [{ ...group, isActive: false }], total: 1, page: 1, pageSize: 40 });
  vi.mocked(roles.listSysRoles).mockResolvedValue({ items: [{ ...role, isActive: false }], total: 1, page: 1, pageSize: 40 });
  if (kind === 'user') vi.mocked(users.getSysUser).mockResolvedValue(tab === 'Roles'
    ? { ...user, sysRoleIds: [role.id], assignedRoles: [{ id: role.id, code: role.code, name: role.name,
      isSystemRole: false, isActive: false, isSystemAssignment: protectedAssignment }] }
    : { ...user, sysGroupIds: [group.id], assignedGroups: [{ id: group.id, code: group.code, name: group.name,
      description: group.description, groupSource: 'Internal', externalAccountName: '', groupIsActive: false,
      assigned: true, source: protectedAssignment ? 'ActiveDirectory' : 'Internal', canManage: !protectedAssignment }] });
  if (kind === 'group') vi.mocked(groups.getSysGroup).mockResolvedValue(tab === 'Roles'
    ? { ...group, sysRoleIds: [role.id], assignedRoles: [assignedRole] }
    : { ...group, sysUserIds: [user.id], assignedUsers: [assignedUser] });
  if (kind === 'role') vi.mocked(roles.getSysRole).mockResolvedValue(tab === 'Grupos'
    ? { ...role, sysGroupIds: [group.id], assignedGroups: [assignedGroup] }
    : { ...role, sysUserIds: [user.id], assignedUsers: [assignedUser] });
}

it.each(relations)('permite retirar una relación inactiva y conserva el borrador al rechazar el descarte (%s/%s)', async (kind, tab, label) => {
  assignInactive(kind, tab);
  open(kind);
  fireEvent.click(await screen.findByRole('tab', { name: tab }));
  const assigned = await screen.findByRole('option', { name: new RegExp(label) });
  expect(assigned.getAttribute('aria-disabled')).not.toBe('true');
  await waitFor(() => expect(client.isFetching()).toBe(0));
  fireEvent.click(assigned);
  await waitFor(() => expect(screen.getByRole('button', { name: /Quitar seleccionados/ }).hasAttribute('disabled')).toBe(false));
  fireEvent.click(screen.getByRole('button', { name: /Quitar seleccionados/ }));
  // El candidato inactivo sigue sin poder agregarse como una asignación nueva.
  await waitFor(() => expect(screen.getByRole('option', { name: new RegExp(label) }).getAttribute('aria-disabled')).toBe('true'));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  expect(await screen.findByRole('dialog', { name: 'Cambios sin guardar' })).toBeTruthy();
  expect(screen.getAllByRole('dialog')).toHaveLength(1);
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(screen.getByRole('button', { name: /Quitar seleccionados/ }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  fireEvent.click(within(await screen.findByRole('dialog', { name: 'Confirmar cambios' })).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(api.raw).toHaveBeenCalledTimes(1));
  const payload = JSON.parse(String(vi.mocked(api.raw).mock.calls[0][1]?.body));
  const field = tab === 'Roles' ? 'sysRoleIds' : tab === 'Grupos' ? 'sysGroupIds' : 'sysUserIds';
  expect(payload[field]).toEqual([]);
  expect(payload.rowVersion).toBe(kind === 'user' ? 'usuario-original' : kind === 'group' ? 'grupo-original' : 'rol-original');
  expect(payload[field === 'sysRoleIds' ? 'sysRoleCollectionVersion' : field === 'sysGroupIds' ? 'sysGroupCollectionVersion' : 'sysUserCollectionVersion'])
    .toBe(field === 'sysRoleIds' ? 'roles-originales' : field === 'sysGroupIds' ? 'grupos-originales' : 'usuarios-originales');
  // La respuesta de conflicto no borra la retirada ni autoriza el cierre.
  await waitFor(() => expect(screen.getByRole('button', { name: 'Guardar cambios' }).hasAttribute('disabled')).toBe(false));
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await screen.findByText('Ficha cerrada');
});

it.each(relations)('la inactividad no permite quitar una asignación protegida (%s/%s)', async (kind, tab, label) => {
  assignInactive(kind, tab, true);
  open(kind);
  fireEvent.click(await screen.findByRole('tab', { name: tab }));
  expect((await screen.findByRole('option', { name: new RegExp(label) })).getAttribute('aria-disabled')).toBe('true');
  expect(screen.getByRole('button', { name: /Quitar seleccionados/ }).hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar ficha' }));
  await screen.findByText('Ficha cerrada');
  expect(screen.queryByRole('dialog')).toBeNull();
  expect(api.raw).not.toHaveBeenCalled();
});
