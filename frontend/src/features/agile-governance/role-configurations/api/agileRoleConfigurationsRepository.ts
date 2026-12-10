import { api, ApiError, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type {
  AgileRoleConfigurationSummary,
  AgileRoleConfigurationRecord,
  CreateAgileRoleConfigurationRequest,
  AgileRoleConfigurationEditableFields,
} from '../domain/agileRoleConfiguration.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileStatus } from '../../shared/domain/agileCommon.types';

export interface AgileRoleConfigurationListRequest {
  page: number;
  pageSize: number;
  search: string;
  status?: AgileStatus;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  agileRoleId?: EntityId;
  structureType?: AgileStructureKind;
  structureId?: EntityId;
}

export function listAgileRoleConfigurations(
  request: AgileRoleConfigurationListRequest, signal?: AbortSignal
): Promise<PagedResult<AgileRoleConfigurationSummary>> {
  const params = new URLSearchParams({
    page: String(request.page),
    pageSize: String(request.pageSize),
    search: request.search,
  });
  if (request.structureType) params.set('structureType', request.structureType);
  if (request.structureId) params.set('structureId', String(request.structureId));
  if (request.agileRoleId) params.set('agileRoleId', String(request.agileRoleId));
  if (request.status) params.set('status', request.status);
  if (request.sortBy) params.set('sortBy', request.sortBy);
  if (request.sortDir) params.set('sortDir', request.sortDir);
  return api.raw<PagedResult<AgileRoleConfigurationSummary>>(
    `/api/agile/structureroleconfigurations?${params.toString()}`, { signal: signal }
  );
}

export function getAgileRoleConfigurationById(id: EntityId, signal?: AbortSignal): Promise<AgileRoleConfigurationRecord> {
  return api.raw<AgileRoleConfigurationRecord>(`/api/agile/structureroleconfigurations/${id}`, { signal: signal });
}

export function loadAgileRoleConfigurationRecords(
  ids: readonly string[],
): Promise<readonly AgileRoleConfigurationSummary[]> {
  return Promise.all(ids.map(item => getAgileRoleConfigurationById(item)));
}

export async function getAgileRoleConfiguration(
  reference: Pick<
    AgileRoleConfigurationSummary,
    'id'
  >, signal?: AbortSignal
): Promise<AgileRoleConfigurationRecord> {
  return getAgileRoleConfigurationById(reference.id, signal);
}

export async function resolveAgileRoleConfiguration(
  id: EntityId, signal?: AbortSignal
): Promise<AgileRoleConfigurationRecord | null> {
  try { return await getAgileRoleConfigurationById(id, signal); }
  catch (error) {
    if (error instanceof ApiError && error.status === 404) return null;
    throw error;
  }
}

export function createAgileRoleConfiguration(
  payload: CreateAgileRoleConfigurationRequest,
): Promise<AgileRoleConfigurationRecord> {
  return api.raw<AgileRoleConfigurationRecord>('/api/agile/structureroleconfigurations', {
    method: 'POST',
    body: JSON.stringify(payload),
  });
}

export function patchAgileRoleConfiguration(
  id: EntityId,
  request: PatchRequest<AgileRoleConfigurationEditableFields>,
): Promise<AgileRoleConfigurationRecord> {
  return api.raw<AgileRoleConfigurationRecord>(`/api/agile/structureroleconfigurations/${id}`, {
    method: 'PATCH',
    body: JSON.stringify(request),
  });
}

export function deleteAgileRoleConfiguration(
  id: EntityId,
  rowVersion: string,
  reason: string,
): Promise<void> {
  const params = new URLSearchParams({ rowVersion, reason });
  return api.raw<void>(`/api/agile/structureroleconfigurations/${id}?${params.toString()}`, {
    method: 'DELETE',
  });
}
