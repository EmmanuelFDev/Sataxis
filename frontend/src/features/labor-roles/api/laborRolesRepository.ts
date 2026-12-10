import type { OrganizationScope } from '@/shared/api/organizationScope';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import {
  deleteLaborRoleResponseSchema,
  laborRoleListItemDtoSchema,
  laborRoleModelDetailDtoSchema,
  laborRolePagedResponseSchema,
  organizationLaborRolePagedResponseSchema,
  saveLaborRoleModelRequestSchema,
  type DeleteLaborRoleResponse,
  type SaveLaborRoleModelRequest,
} from './laborRoleSchemas';
import {
  mapLaborRoleDetail,
  mapLaborRoleListItem,
} from '../domain/laborRoleMapper';
import type {
  LaborRoleDetail,
  LaborRoleListItem,
  LaborRoleStatus,
} from '../domain/laborRoleTypes';

export interface ListLaborRolesRequest {
  page: number;
  pageSize: number;
  search?: string;
  status?: LaborRoleStatus;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  organizationScope?: OrganizationScope;
  pairId?: EntityId;
  entityId?: EntityId;
  source?: string;
}

export async function listLaborRoles(
  paramsOrPage: ListLaborRolesRequest | number = 1,
  pageSize = 50,
  search?: string,
  options?: { sortBy?: string; sortDir?: 'asc' | 'desc' }, signal?: AbortSignal
): Promise<PagedResult<LaborRoleListItem>> {
  const req: ListLaborRolesRequest =
    typeof paramsOrPage === 'number'
      ? {
          page: paramsOrPage,
          pageSize,
          search,
          sortBy: options?.sortBy ?? 'Name',
          sortDir: options?.sortDir ?? 'asc',
        }
      : paramsOrPage;

  const response = await api.list<unknown>(
    req.organizationScope ? 'organizationtree/laborroles' : 'laborroles',
    req.page,
    req.pageSize,
    req.search || undefined,
    {
      sortBy: req.sortBy ?? 'Name',
      sortDir: req.sortDir ?? 'asc',
      filters: { isDeleted: 'false', ...(req.status ? { status: req.status } : {}),
        ...(req.organizationScope ? { organizationScopeType: req.organizationScope.type, organizationScopeId: String(req.organizationScope.id), organizationScopeIncludeDescendants: String(req.organizationScope.includeDescendants ?? true) } : {}),
        ...(req.pairId ? { pairId: String(req.pairId) } : {}),
        ...(req.entityId ? { entityId: String(req.entityId) } : {}),
        ...(req.source !== undefined ? { source: req.source } : {}),
      },
    }, signal
  );
  if (req.organizationScope) {
    const parsed = organizationLaborRolePagedResponseSchema.parse(response);
    return { ...parsed, items: parsed.items.map(({ definition, source }) => ({ ...mapLaborRoleListItem(definition), organizationSource: source })) };
  }
  const parsed = laborRolePagedResponseSchema.parse(response);

  return {
    items: parsed.items.map(mapLaborRoleListItem),
    total: parsed.total,
    page: parsed.page,
    pageSize: parsed.pageSize,
  };
}

export function loadLaborRoleRecords(
  laborRoleIds: readonly string[],
): Promise<readonly LaborRoleListItem[]> {
  return Promise.all(
    laborRoleIds.map(async id => {
      const response = await api.get<unknown>('laborroles', id);
      const parsed = laborRoleListItemDtoSchema.parse(response);
      return mapLaborRoleListItem(parsed);
    }),
  );
}

export async function getLaborRoleModel(
  laborRoleId: EntityId, signal?: AbortSignal
): Promise<LaborRoleDetail> {
  const response = await api.raw<unknown>(
    `/api/laborroles/${laborRoleId}/model`, { signal: signal }
  );
  const parsed = laborRoleModelDetailDtoSchema.parse(response);
  return mapLaborRoleDetail(parsed);
}

export async function createLaborRoleModel(
  payload: SaveLaborRoleModelRequest,
): Promise<LaborRoleDetail> {
  const request = saveLaborRoleModelRequestSchema.parse(payload);
  const response = await api.raw<unknown>('/api/laborroles/model', {
    method: 'POST',
    body: JSON.stringify(request),
  });
  const parsed = laborRoleModelDetailDtoSchema.parse(response);
  return mapLaborRoleDetail(parsed);
}

export async function updateLaborRoleModel(
  laborRoleId: EntityId,
  payload: SaveLaborRoleModelRequest,
  baseline: SaveLaborRoleModelRequest,
): Promise<LaborRoleDetail> {
  const project = (value: SaveLaborRoleModelRequest) => ({
    code: value.code.trim(), name: value.name.trim(), description: value.description?.trim() ?? '',
    criticality: value.criticality ?? 'Medium', status: value.status ?? 'Active',
    technicalRoleIds: [...value.technicalRoleIds].sort(),
    technicalPermissionIds: [...value.technicalPermissionIds].sort(),
  });
  const request = buildPartialUpdate(project(baseline), project(saveLaborRoleModelRequestSchema.parse(payload)), baseline.rowVersion ?? undefined);
  if (!request) return getLaborRoleModel(laborRoleId);
  const body = { ...request, operationReason: payload.reason?.trim() || null };
  const response = await api.raw<unknown>(
    `/api/laborroles/${laborRoleId}/model`,
    {
      method: 'PATCH',
      body: JSON.stringify(body),
    },
  );
  const parsed = laborRoleModelDetailDtoSchema.parse(response);
  return mapLaborRoleDetail(parsed);
}

export async function deleteLaborRole(
  laborRoleId: EntityId,
  operationReason: string | null,
): Promise<DeleteLaborRoleResponse> {
  const response = await api.raw<unknown>(`/api/laborroles/${laborRoleId}`, {
    method: 'DELETE', body: JSON.stringify({ operationReason }),
  });
  return deleteLaborRoleResponseSchema.parse(response ?? {});
}
