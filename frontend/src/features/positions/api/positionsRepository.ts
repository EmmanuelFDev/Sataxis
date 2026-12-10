import type { OrganizationScope } from '@/shared/api/organizationScope';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import {
  deletePositionResponseSchema,
  positionDetailDtoSchema,
  positionListItemDtoSchema,
  positionPagedResponseSchema,
  organizationPositionPagedResponseSchema,
  savePositionRequestSchema,
  type DeletePositionResponse,
  type SavePositionRequest,
} from './positionSchemas';
import {
  mapPositionDetail,
  mapPositionListItem,
} from '../domain/positionMapper';
import type {
  PositionDetail,
  PositionListItem,
  PositionStatus,
} from '../domain/types/positionTypes';

export interface ListPositionsRequest {
  page: number;
  pageSize: number;
  search?: string;
  status?: PositionStatus;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  organizationScope?: OrganizationScope;
  entityId?: EntityId;
  laborRoleId?: EntityId;
  organizationUnitId?: EntityId;
}

export async function listPositions(
  paramsOrPage: ListPositionsRequest | number = 1,
  pageSize = 50,
  search?: string,
  options?: { sortBy?: string; sortDir?: 'asc' | 'desc' }, signal?: AbortSignal
): Promise<PagedResult<PositionListItem>> {
  const req: ListPositionsRequest =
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
    req.organizationScope ? 'organizationtree/positions' : 'positions',
    req.page,
    req.pageSize,
    req.search || undefined,
    {
      sortBy: req.sortBy ?? 'Name',
      sortDir: req.sortDir ?? 'asc',
      filters: { isDeleted: 'false', ...(req.status ? { status: req.status } : {}),
        ...(req.organizationScope ? { organizationScopeType: req.organizationScope.type, organizationScopeId: String(req.organizationScope.id), organizationScopeIncludeDescendants: String(req.organizationScope.includeDescendants ?? true) } : {}),
        ...(req.entityId ? { entityId: String(req.entityId) } : {}),
        ...(req.laborRoleId ? { laborRoleId: String(req.laborRoleId) } : {}),
        ...(req.organizationUnitId ? { organizationUnitId: String(req.organizationUnitId) } : {}),
      },
    }, signal
  );
  if (req.organizationScope) {
    const parsed = organizationPositionPagedResponseSchema.parse(response);
    return { ...parsed, items: parsed.items.map(({ definition, ...organizationContext }) => ({ ...mapPositionListItem(definition), organizationContext })) };
  }
  const parsed = positionPagedResponseSchema.parse(response);

  return {
    items: parsed.items.map(mapPositionListItem),
    total: parsed.total,
    page: parsed.page,
    pageSize: parsed.pageSize,
  };
}

export function loadPositionRecords(
  positionIds: readonly string[],
): Promise<readonly PositionListItem[]> {
  return Promise.all(
    positionIds.map(async id => {
      const response = await api.get<unknown>('positions', id);
      const parsed = positionListItemDtoSchema.parse(response);
      return mapPositionListItem(parsed);
    }),
  );
}

export async function getPositionLaborRoleModel(
  positionId: EntityId, signal?: AbortSignal
): Promise<PositionDetail> {
  const response = await api.raw<unknown>(
    `/api/positions/${positionId}/laborrolemodel`, { signal: signal }
  );
  const parsed = positionDetailDtoSchema.parse(response);
  return mapPositionDetail(parsed);
}

export async function createPositionLaborRoleModel(
  payload: SavePositionRequest,
): Promise<PositionDetail> {
  const request = savePositionRequestSchema.parse(payload);
  const response = await api.raw<unknown>('/api/positions/laborrolemodel', {
    method: 'POST',
    body: JSON.stringify(request),
  });
  const parsed = positionDetailDtoSchema.parse(response);
  return mapPositionDetail(parsed);
}

export function previewPositionApprovals(payload: SavePositionRequest, positionId?: EntityId) {
  const { operationReason: _reason, ...definition } = savePositionRequestSchema.parse(payload);
  const route = positionId ? `/api/positions/${positionId}/laborrolemodel` : '/api/positions/laborrolemodel';
  return api.post<ApprovalPreview>(`${route}/approval-preview`, definition, { query: true });
}

export async function updatePositionLaborRoleModel(
  positionId: EntityId,
  payload: SavePositionRequest,
  baseline: SavePositionRequest,
): Promise<PositionDetail> {
  const project = (value: SavePositionRequest) => ({
    code: value.code.trim(), name: value.name.trim(), description: value.description?.trim() ?? '',
    criticality: value.criticality ?? 'Medium', status: value.status ?? 'Active',
    responsiblePersonId: value.responsiblePersonId ?? null,
    laborRoleIds: [...value.laborRoleIds].sort(),
  });
  const request = buildPartialUpdate(project(baseline), project(savePositionRequestSchema.parse(payload)), baseline.rowVersion ?? undefined, payload.operationReason);
  if (!request) return getPositionLaborRoleModel(positionId);
  const response = await api.raw<unknown>(
    `/api/positions/${positionId}/laborrolemodel`,
    {
      method: 'PATCH',
      body: JSON.stringify(request),
    },
  );
  const parsed = positionDetailDtoSchema.parse(response);
  return mapPositionDetail(parsed);
}

export async function deletePosition(
  positionId: EntityId,
  operationReason: string | null,
): Promise<DeletePositionResponse> {
  const response = await api.raw<unknown>(`/api/positions/${positionId}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) });
  return deletePositionResponseSchema.parse(response ?? {});
}
