import { api, type PagedResult } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import { mapCostCenter } from '../domain/costCenterMapper';
import type { CostCenter, CostCenterSavePayload } from '../domain/costCenterTypes';
import {
  costCenterDeleteResultSchema,
  costCenterDtoSchema,
  costCenterPagedResponseSchema,
  saveCostCenterRequestSchema,
  type CostCenterDeleteResult,
} from './costCenterSchemas';

export interface ListCostCentersRequest {
  page: number;
  pageSize: number;
  search: string;
  status: 'all' | 'Active' | 'Inactive';
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

export async function listCostCenters({
  page,
  pageSize,
  search,
  status,
  sortBy = 'name',
  sortDir = 'asc',
}: ListCostCentersRequest, signal?: AbortSignal): Promise<PagedResult<CostCenter>> {
  const response = await api.list<unknown>(
    'costcenters',
    page,
    pageSize,
    search || undefined,
    {
      sortBy,
      sortDir,
      filters: { isDeleted: 'false', ...(status === 'all' ? {} : { status }) },
    }, signal
  );
  const parsed = costCenterPagedResponseSchema.parse(response);

  return {
    items: parsed.items.map(mapCostCenter),
    total: parsed.total,
    page: parsed.page,
    pageSize: parsed.pageSize,
  };
}

export async function getCostCenter(id: EntityId, signal?: AbortSignal): Promise<CostCenter> {
  const response = await api.get<unknown>('costcenters', id, signal);
  return mapCostCenter(costCenterDtoSchema.parse(response));
}

export function loadCostCenterRecords(
  ids: readonly string[],
): Promise<readonly CostCenter[]> {
  return Promise.all(ids.map(item => getCostCenter(item)));
}

export async function createCostCenter(payload: CostCenterSavePayload): Promise<CostCenter> {
  const request = saveCostCenterRequestSchema.parse(payload);
  const response = await api.create<unknown>('costcenters', request);
  return mapCostCenter(costCenterDtoSchema.parse(response));
}

export async function updateCostCenter(
  id: EntityId,
  original: CostCenter,
  payload: CostCenterSavePayload,
): Promise<CostCenter> {
  const originalRequest = saveCostCenterRequestSchema.parse({
    ...original,
    personIds: original.persons?.map((person) => person.id) ?? [],
  });
  const updatedRequest = saveCostCenterRequestSchema.parse({
    ...payload,
    companyId: original.companyId,
  });
  // La selección de Identidades no tiene orden funcional.
  originalRequest.personIds?.sort();
  updatedRequest.personIds?.sort();
  const request = buildPartialUpdate(originalRequest, updatedRequest, original.rowVersion, payload.operationReason);
  if (!request) return original;
  const response = await api.raw<unknown>(`/api/costcenters/${id}`, { method: 'PATCH', body: JSON.stringify(request) });
  return mapCostCenter(costCenterDtoSchema.parse(response));
}

export async function updateCostCenterStatus(original: CostCenter, status: CostCenter['status'], reason: string | null): Promise<CostCenter> {
  const request = buildPartialUpdate({ status: original.status }, { status }, original.rowVersion, reason);
  if (!request) return original;
  const response = await api.raw<unknown>(`/api/costcenters/${original.id}`, { method: 'PATCH', body: JSON.stringify(request) });
  return mapCostCenter(costCenterDtoSchema.parse(response));
}

export async function deleteCostCenter(id: EntityId, operationReason: string | null): Promise<CostCenterDeleteResult> {
  const response = await api.raw<unknown>(`/api/costcenters/${id}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) });
  return costCenterDeleteResultSchema.parse(response);
}
