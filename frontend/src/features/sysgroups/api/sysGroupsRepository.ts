import type { SysGroupRolesResponse } from '../SysGroupRolesResponse';
import { api } from "../../../services/api";
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { EntityId } from "@/shared/entityId";
import { loadReferencePages } from '@/services/loadReferencePages';
import type { LifecycleDeleteResponse, SysGroup, SysGroupInput, SysRoleResponse } from "../sysGroupTypes";

export type SysGroupStatusFilter = 'all' | 'active' | 'inactive';

export function listSysGroups(
  page = 1,
  pageSize = 20,
  search = '',
  status: SysGroupStatusFilter = 'all',
  sort: ColumnSort | null = null,
  groupSource?: 'Internal' | 'ActiveDirectory', signal?: AbortSignal
) {
  return api.list<SysGroup>("sysgroups", page, pageSize, search || undefined,
    {
      sortBy: sort?.field ?? "name",
      sortDir: sort?.direction ?? "asc",
      filters: { isActive: status === 'all' ? undefined : status === 'active', groupSource },
    }, signal);
}

export function listAllSysGroups() {
  return loadReferencePages((page, pageSize) => listSysGroups(page, pageSize));
}

export function getSysGroup(id: EntityId, signal?: AbortSignal) {
  return api.raw<SysGroup>(`/api/sysgroups/${id}`, { signal: signal });
}

export function loadSysGroupRecords(
  ids: readonly string[],
): Promise<readonly SysGroup[]> {
  return Promise.all(ids.map(item => getSysGroup(item)));
}

export function createSysGroup(payload: SysGroupInput & { sysRoleIds?: EntityId[]; sysUserIds?: EntityId[] }) {
  return api.create<SysGroup>("sysgroups", payload);
}

export function updateSysGroupDefinition(original: SysGroup, payload: SysGroupInput & { sysRoleIds: EntityId[]; sysUserIds: EntityId[] }, collectionVersion: string, userCollectionVersion: string) {
  return api.raw<SysGroup>(`/api/sysgroups/${original.id}`, {
    method: 'PUT',
    body: JSON.stringify({ ...payload, rowVersion: original.rowVersion, sysRoleCollectionVersion: collectionVersion, sysUserCollectionVersion: userCollectionVersion }),
  });
}

export async function updateSysGroup(original: SysGroup, payload: SysGroupInput) {
  const project = (value: SysGroupInput): SysGroupInput => ({
    code: value.code, name: value.name, description: value.description, groupSource: value.groupSource,
    externalAccountName: value.externalAccountName,
    isActive: value.isActive,
  });
  const request = buildPartialUpdate(project(original), project(payload), original.rowVersion, payload.operationReason ?? null);
  return request ? api.raw<SysGroup>(`/api/sysgroups/${original.id}`, { method: 'PATCH', body: JSON.stringify(request) }) : original;
}

export function deleteSysGroup(id: EntityId, operationReason: string | null) {
  return api.raw<LifecycleDeleteResponse>(`/api/sysgroups/${id}`, {
    method: 'DELETE', body: JSON.stringify({ operationReason }),
  });
}

export function loadSysGroupRoles(id: EntityId) {
  return api.raw<SysGroupRolesResponse>(`/api/sysgroups/${id}/sysroles`);
}

export function listSysRoles() {
  return api.list<SysRoleResponse>("sysroles", 1, 1000, undefined, { sortBy: "name", sortDir: "asc" });
}

export function syncSysGroupRoles(id: EntityId, sysRoleIds: EntityId[], collectionVersion: string, operationReason: string | null) {
  return api.post<SysGroupRolesResponse>(`/api/sysgroups/${id}/sysroles/sync`, { sysRoleIds, collectionVersion, operationReason });
}
