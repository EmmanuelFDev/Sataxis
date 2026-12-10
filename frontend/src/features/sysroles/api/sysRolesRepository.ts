import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type {
  LifecycleDeleteResponse,
  SysMenuPermission,
  SysRoleRow,
} from '../sysRolesModel';

export type SysRoleStatusFilter = 'all' | 'active' | 'inactive';

export type SaveSysRoleInput = {
  code: string;
  name: string;
  description: string;
  isActive: boolean;
  sysMenuPermissionsJson: string;
  sysUserIds: EntityId[];
  sysGroupIds: EntityId[];
  operationReason?: string | null;
  resourcePermissionKeys?: string[];
};

export type SysRoleFormState = Omit<SaveSysRoleInput, 'sysMenuPermissionsJson' | 'operationReason' | 'resourcePermissionKeys'> & {
  operationReason: string;
  permissions: SysMenuPermission[];
  resourcePermissionKeys: string[];
};

export type ResourcePermissionOption = { key: string; resource: string; action: string; groupKey?: string | null; requiredForRecovery?: boolean };

export function getResourcePermissionOptions(signal?: AbortSignal) {
  return api.raw<ResourcePermissionOption[]>('/api/sysroles/resource-permissions', { signal });
}

export function listSysRoles(
  page = 1,
  pageSize = 20,
  search = '',
  status: SysRoleStatusFilter = 'all',
  sort: ColumnSort | null = null, signal?: AbortSignal
) {
  return api.list<SysRoleRow>('sysroles', page, pageSize, search || undefined, {
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
    filters: { isActive: status === 'all' ? undefined : status === 'active' },
  }, signal);
}

export function getSysRole(id: EntityId, signal?: AbortSignal) {
  return api.raw<SysRoleRow>(`/api/sysroles/${id}`, { signal: signal });
}

export function loadSysRoleRecords(
  ids: readonly string[],
): Promise<readonly SysRoleRow[]> {
  return Promise.all(ids.map(item => getSysRole(item)));
}

export function createSysRole(payload: SaveSysRoleInput) {
  return api.create<SysRoleRow>('sysroles', payload);
}

export async function updateSysRole(original: SysRoleRow, payload: Omit<SaveSysRoleInput, 'sysUserIds' | 'sysGroupIds'>) {
  const project = (value: typeof payload) => ({ code: value.code, name: value.name, description: value.description,
    isActive: value.isActive, sysMenuPermissionsJson: value.sysMenuPermissionsJson });
  const patch = buildPartialUpdate(project(original), project(payload), original.rowVersion, payload.operationReason ?? null);
  return patch ? api.raw<SysRoleRow>(`/api/sysroles/${original.id}`, { method: 'PATCH', body: JSON.stringify(patch) }) : original;
}

export async function updateSysRoleDefinition(original: SysRoleRow, payload: SaveSysRoleInput) {
  if (!original.rowVersion || !original.sysUserCollectionVersion || !original.sysGroupCollectionVersion)
    throw new Error('Faltan las versiones originales del Rol o sus asignaciones.');
  return api.raw<SysRoleRow>(`/api/sysroles/${original.id}`, {
    method: 'PUT',
    body: JSON.stringify({ ...payload, rowVersion: original.rowVersion,
      sysUserCollectionVersion: original.sysUserCollectionVersion, sysGroupCollectionVersion: original.sysGroupCollectionVersion }),
  });
}

export function deleteSysRole(id: EntityId, operationReason: string | null) {
  return api.raw<LifecycleDeleteResponse>(`/api/sysroles/${id}`, {
    method: 'DELETE', body: JSON.stringify({ operationReason }),
  });
}
