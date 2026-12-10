import { describe, expect, it } from 'vitest';
import {
  defaultSysMenuPermissions,
  normalizeSysMenuPermissions,
  serializeSysMenuPermissions,
  setMenuPermissionAction,
  type SysMenuPermissionModel,
  type SysRoleRow,
} from './sysRolesModel';

describe('permisos de Menú de un Rol', () => {
  it('omite las filas históricas de tareas y aprobaciones al cargar o guardar', () => {
    const basic = { menuKey: 'reports', view: true, create: false, edit: false, delete: false };
    const legacy = [basic, { ...basic, menuKey: 'access-change-tasks', dispatch: true },
      { ...basic, menuKey: 'access-change-approve', decide: true }];
    const role = { sysMenuPermissionsJson: JSON.stringify({ version: 3, permissions: legacy }) } as SysRoleRow;
    const draft = normalizeSysMenuPermissions(role);
    const saved = JSON.parse(serializeSysMenuPermissions(legacy)) as SysMenuPermissionModel;
    expect(draft.some(row => row.menuKey.startsWith('access-change-'))).toBe(false);
    expect(draft.find(row => row.menuKey === basic.menuKey)).toEqual(basic);
    expect(saved.permissions).toEqual([basic]);
  });

  it('conserva las acciones básicas de los módulos que siguen en Menú', () => {
    const [row] = defaultSysMenuPermissions();
    const updated = setMenuPermissionAction(row, 'edit', true);
    expect(updated).toMatchObject({ view: true, edit: true });
    expect(setMenuPermissionAction(updated, 'view', false)).toEqual(row);
  });
});
