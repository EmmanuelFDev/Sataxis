import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { technicalPlatformPayloadFrom } from '../domain/technicalPlatformModel';
import { api } from '../../../services/api';
import type { TechnicalPlatform, SaveTechnicalPlatformRequest } from './technicalPlatformContracts';
import type { TechnicalPlatformStatusFilter } from '../domain/technicalPlatformModel';
import type { EntityId } from '@/shared/entityId';
import { validatePersonFunctionDraft } from '@/shared/hooks/usePersonFunctionPolicy';

export interface TechnicalPlatformListRequest { page: number; pageSize: number; search?: string; sortBy: string; sortDir: 'asc' | 'desc'; status: TechnicalPlatformStatusFilter; }
export function listTechnicalPlatforms(request: TechnicalPlatformListRequest, signal?: AbortSignal) { return api.list<TechnicalPlatform>('technicalplatforms', request.page, request.pageSize, request.search, { sortBy: request.sortBy, sortDir: request.sortDir, filters: request.status === 'All' ? {} : { status: request.status } }, signal); }
export function getTechnicalPlatform(id: EntityId, signal?: AbortSignal) { return api.get<TechnicalPlatform>('technicalplatforms', id, signal); }
export function loadTechnicalPlatformRecords(ids: readonly string[]): Promise<readonly TechnicalPlatform[]> {
  return Promise.all(ids.map(item => getTechnicalPlatform(item)));
}
export async function createTechnicalPlatform(request: SaveTechnicalPlatformRequest) {
  await validateFunctions(request);
  return api.create<TechnicalPlatform>('technicalplatforms', request);
}
export async function updateTechnicalPlatform(original: TechnicalPlatform, request: Partial<SaveTechnicalPlatformRequest>) {
  const { operationReason, ...changes } = request;
  const before = technicalPlatformPayloadFrom(original);
  const after = { ...before, ...changes };
  const patch = buildPartialUpdate(before, after, original.rowVersion, operationReason);
  if (!patch) return original;
  await validateFunctions(after, original.id);
  return api.raw<TechnicalPlatform>(`/api/technicalplatforms/${original.id}`, { method: 'PATCH', body: JSON.stringify(patch) });
}
function validateFunctions(request: SaveTechnicalPlatformRequest, id?: EntityId) {
  return validatePersonFunctionDraft({
    entityType: 'TechnicalPlatform', entityId: id, status: request.status,
    functions: { TechnicalOwner: request.technicalOwnerPersonId, FunctionalOwner: request.functionalOwnerPersonId, SecurityOwner: request.securityOwnerPersonId },
  });
}
export function deleteTechnicalPlatform(id: EntityId, operationReason: string | null) {
  return api.raw<unknown>(`/api/technicalplatforms/${id}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) });
}
