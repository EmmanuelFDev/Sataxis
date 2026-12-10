import { api, type PagedResult } from '@/services/api';
import type { PatchRequest } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import type { AgileStatus } from '../../../shared/domain/agileCommon.types';
import type {
  AgileStructureDetailDto,
  AgileStructureDetailResponse,
  AgileStructureSummaryDto,
  SaveAgileStructureDto,
} from './agileStructure.contracts';

export interface AgileStructureListRequest {
  page: number;
  pageSize: number;
  search: string;
  status?: AgileStatus;
  tribeId?: EntityId;
  businessProcessId?: EntityId;
  validityBucket?: 'current' | 'scheduled' | 'history';
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

function buildListUrl(resourcePath: string, request: AgileStructureListRequest) {
  const params = new URLSearchParams({
    page: String(request.page),
    pageSize: String(request.pageSize),
    search: request.search,
  });
  if (request.status) params.set('status', request.status);
  if (request.tribeId) params.set('tribeId', String(request.tribeId));
  if (request.businessProcessId) params.set('businessProcessId', String(request.businessProcessId));
  if (request.validityBucket) params.set('validityBucket', request.validityBucket);
  if (request.sortBy) params.set('sortBy', request.sortBy);
  if (request.sortDir) params.set('sortDir', request.sortDir);
  return `${resourcePath}?${params.toString()}`;
}

export function listAgileStructureDtos(
  resourcePath: string,
  request: AgileStructureListRequest, signal?: AbortSignal
) {
  return api.raw<PagedResult<AgileStructureSummaryDto>>(buildListUrl(resourcePath, request), { signal: signal });
}

function normalizeDetail(dto: AgileStructureDetailResponse): AgileStructureDetailDto {
  return {
    ...dto,
    tribeId: dto.tribeId ?? null,
    ownerPersonId: dto.ownerPersonId ?? null,
    productOwnerPersonId: dto.productOwnerPersonId ?? null,
    technicalLeadPersonId: dto.technicalLeadPersonId ?? null,
    functionalOwnerPersonId: dto.functionalOwnerPersonId ?? null,
    sponsorOrganizationUnitId: dto.sponsorOrganizationUnitId ?? null,
  };
}

export async function getAgileStructureDto(resourcePath: string, id: EntityId, signal?: AbortSignal) {
  return normalizeDetail(await api.raw<AgileStructureDetailResponse>(`${resourcePath}/${id}`, { signal: signal }));
}

export async function createAgileStructureDto(
  resourcePath: string,
  payload: SaveAgileStructureDto,
) {
  return normalizeDetail(await api.raw<AgileStructureDetailResponse>(resourcePath, {
    method: 'POST',
    body: JSON.stringify(payload),
  }));
}

export async function updateAgileStructureDto<TChanges extends object>(
  resourcePath: string,
  id: EntityId,
  request: PatchRequest<TChanges>,
) {
  return normalizeDetail(await api.raw<AgileStructureDetailResponse>(`${resourcePath}/${id}`, {
    method: 'PATCH',
    body: JSON.stringify(request),
  }));
}

export function deleteAgileStructureDto(
  resourcePath: string,
  id: EntityId,
  reason: string,
) {
  return api.raw<void>(
    `${resourcePath}/${id}?reason=${encodeURIComponent(reason)}`,
    { method: 'DELETE' },
  );
}
