import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type { AgileStatus } from '../../shared/domain/agileCommon.types';
import type { AgileRoleDetail, AgileRoleSummary, CreateAgileRoleRequest } from '../domain/agileRole.types';

export interface AgileRoleListRequest {
  page: number;
  pageSize: number;
  search: string;
  status?: AgileStatus;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export function listAgileRoles(request: AgileRoleListRequest, signal?: AbortSignal): Promise<PagedResult<AgileRoleSummary>> {
  const params = new URLSearchParams({
    page: String(request.page),
    pageSize: String(request.pageSize),
    search: request.search,
  });
  if (request.status) params.set('status', request.status);
  if (request.sortBy) params.set('sortBy', request.sortBy);
  if (request.sortDir) params.set('sortDir', request.sortDir);
  return api.raw<PagedResult<AgileRoleSummary>>(`/api/agile/roles?${params.toString()}`, { signal: signal });
}

export function getAgileRole(id: EntityId, signal?: AbortSignal): Promise<AgileRoleDetail> {
  return api.raw<AgileRoleDetail>(`/api/agile/roles/${id}/model`, { signal: signal });
}

export function getAgileRoleSummary(id: EntityId): Promise<AgileRoleSummary> {
  return api.raw<AgileRoleSummary>(`/api/agile/roles/${id}`);
}

export function loadAgileRoleRecords(
  ids: readonly string[],
): Promise<readonly AgileRoleSummary[]> {
  return Promise.all(ids.map(getAgileRoleSummary));
}

export function createAgileRole(payload: CreateAgileRoleRequest): Promise<AgileRoleDetail> {
  return api.raw<AgileRoleDetail>('/api/agile/roles/model', {
    method: 'POST',
    body: JSON.stringify(payload),
  });
}

export function updateAgileRole<TPut extends object>(
  id: EntityId,
  request: PatchRequest<TPut>,
): Promise<AgileRoleDetail> {
  return api.raw<AgileRoleDetail>(`/api/agile/roles/${id}/model`, {
    method: 'PATCH',
    body: JSON.stringify(request),
  });
}

export function deleteAgileRole(id: EntityId, reason: string): Promise<void> {
  return api.raw<void>(
    `/api/agile/roles/${id}/model?reason=${encodeURIComponent(reason)}`,
    { method: 'DELETE' },
  );
}
