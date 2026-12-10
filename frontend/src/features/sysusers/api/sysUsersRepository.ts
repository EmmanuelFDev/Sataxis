import type { SysUserGroupsResponse } from '../domain/SysUserGroupsResponse';
import type { SysUserRolesResponse } from '../domain/SysUserRolesResponse';
import { api } from "../../../services/api";
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import type { EntityId } from "@/shared/entityId";
import type { LifecycleDeleteResponse, PersonResponse, SaveSysUserInput, SaveSysUserDefinitionInput, SysGroupResponse, SysRoleResponse, SysUser, SystemPasswordPolicy } from "../domain/sysUserTypes";

export function listSysUsers(
  page = 1,
  pageSize = 20,
  search = '',
  status: 'all' | 'active' | 'inactive' = 'all',
  sort: ColumnSort | null = null,
  sysRoleIds: readonly EntityId[] = [], signal?: AbortSignal
) {
  return api.list<SysUser>("sysusers", page, pageSize, search || undefined, {
    sortBy: sort?.field ?? "displayName",
    sortDir: sort?.direction ?? "asc",
    filters: {
      isActive: status === 'all' ? undefined : status === 'active',
      sysRoleIds: sysRoleIds.length > 0 ? sysRoleIds.join(',') : undefined,
    },
  }, signal);
}

export function getSysUser(id: EntityId, signal?: AbortSignal) {
  return api.raw<SysUser>(`/api/sysusers/${id}`, { signal: signal });
}

export function getSystemPasswordPolicy(signal?: AbortSignal) {
  return api.raw<SystemPasswordPolicy>('/api/sysusers/password-policy', { signal });
}

export function loadSysUserRecords(
  ids: readonly string[],
): Promise<readonly SysUser[]> {
  return Promise.all(ids.map(item => getSysUser(item)));
}

export async function sysUserApprovalWarning(id: EntityId) {
  const impact = await api.raw<{ policies: string[]; blocked: { requestId: EntityId; title: string }[] }>(`/api/sysusers/${id}/approval-impact`);
  return [impact.policies.length ? `El Usuario figura como aprobador directo en ${impact.policies.join(', ')}.` : null,
    impact.blocked.length ? `Solicitudes que podrían quedar sin aprobador (${impact.blocked.length})\n${impact.blocked.map(item => `• ${item.title}`).join('\n')}`
      : null].filter(Boolean).join('\n\n');
}

export function getSysUserPerson(id: EntityId, signal?: AbortSignal) {
  return api.raw<PersonResponse>(`/api/persons/${id}`, { signal: signal });
}

export function listSysGroups() {
  return api.list<SysGroupResponse>("sysgroups", 1, 1000, undefined, { sortBy: "name", sortDir: "asc" });
}

export function loadSysUserGroups(id: EntityId) {
  return api.raw<SysUserGroupsResponse>(`/api/sysusers/${id}/sysgroups`);
}

export function listSysRoles(search = '', signal?: AbortSignal) {
  return api.list<SysRoleResponse>("sysroles", 1, 100, search || undefined, { sortBy: "name", sortDir: "asc" }, signal);
}

export function loadSysUserRoles(id: EntityId) {
  return api.raw<SysUserRolesResponse>(`/api/sysusers/${id}/sysroles`);
}

export function createSysUser(payload: SaveSysUserInput) {
  return api.create<SysUser>("sysusers", payload);
}

export async function updateSysUserDefinition(original: SysUser, payload: SaveSysUserDefinitionInput, sysGroupCollectionVersion: string, sysRoleCollectionVersion: string) {
  if (!original.rowVersion || !sysGroupCollectionVersion || !sysRoleCollectionVersion) throw new Error('Faltan las versiones originales del Usuario o sus asignaciones.');
  const authentication = payload.userType !== original.userType || payload.password !== undefined || payload.passwordConfirmation !== undefined;
  const body = { username: payload.username, email: payload.email, displayName: payload.displayName, isActive: payload.isActive,
    personId: payload.personId, rowVersion: original.rowVersion, sysGroupIds: payload.sysGroupIds, sysRoleIds: payload.sysRoleIds,
    sysGroupCollectionVersion, sysRoleCollectionVersion, operationReason: payload.operationReason ?? null,
    ...(authentication ? { userType: payload.userType, password: payload.password ?? null, passwordConfirmation: payload.passwordConfirmation ?? null } : {}) };
  return api.raw<SysUser>(`/api/sysusers/${original.id}${authentication ? '/authentication' : ''}`, { method: 'PUT', body: JSON.stringify(body) });
}

export async function updateSysUser(original: SysUser, payload: SaveSysUserInput) {
  const profile = (value: SaveSysUserInput) => ({ username: value.username, email: value.email, displayName: value.displayName,
    isActive: value.isActive, personId: value.personId });
  const patch = buildPartialUpdate(profile(original), profile(payload), original.rowVersion, payload.operationReason ?? null);
  if (payload.userType !== original.userType
    || payload.password !== undefined || payload.passwordConfirmation !== undefined) {
    throw new Error('El cambio de autenticación requiere guardar la ficha completa con sus asignaciones originales.');
  }
  return patch ? api.raw<SysUser>(`/api/sysusers/${original.id}`, { method: 'PATCH', body: JSON.stringify(patch) }) : original;
}

export function deleteSysUser(id: EntityId, operationReason: string | null) {
  return api.raw<LifecycleDeleteResponse>(`/api/sysusers/${id}`, {
    method: 'DELETE', body: JSON.stringify({ operationReason }),
  });
}

export function syncSysUserGroups(id: EntityId, sysGroupIds: EntityId[], collectionVersion: string, operationReason: string | null) {
  return api.post<SysUserGroupsResponse>(`/api/sysusers/${id}/sysgroups/sync`, { sysGroupIds, collectionVersion, operationReason });
}

export function syncSysUserRoles(id: EntityId, sysRoleIds: EntityId[], collectionVersion: string, operationReason: string | null) {
  return api.post<SysUserRolesResponse>(`/api/sysusers/${id}/sysroles/sync`, { sysRoleIds, collectionVersion, operationReason });
}
