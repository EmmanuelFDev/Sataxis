import { api, type PagedResult } from '@/services/api';
import { loadReferencePages } from '@/services/loadReferencePages';
import {
  bulkCreateOrganizationUnitPositionsRequestSchema,
  bulkCreateOrganizationUnitPositionsResponseSchema,
  contextLaborRoleModelSchema,
  createOrganizationUnitPositionRequestSchema,
  createOrganizationUnitPositionResponseSchema,
  deleteOrganizationUnitPositionResponseSchema,
  organizationUnitPositionDtoSchema,
  organizationUnitPositionEditorSnapshotSchema,
  organizationUnitPositionRelationSearchResponseSchema,
  searchOrganizationUnitPositionItemSchema,
  type BulkCreateOrganizationUnitPositionsRequest,
  type BulkCreateOrganizationUnitPositionsResponse,
  type ContextLaborRoleModelDto,
  type CreateOrganizationUnitPositionRequest,
  type CreateOrganizationUnitPositionResponse,
  type DeleteOrganizationUnitPositionResponse,
  type OrganizationUnitPositionDto,
  type OrganizationUnitPositionEditorSnapshotDto,
  type OrganizationUnitPositionRelation,
  type SearchOrganizationUnitPositionItem,
} from './organizationUnitPositionSchemas';
import type { EntityId } from '@/shared/entityId';

export interface ListOrganizationUnitPositionsRequest {
  page: number;
  pageSize: number;
  search?: string;
}

export interface SearchByOrganizationUnitIdResult {
  items: SearchOrganizationUnitPositionItem[];
  totalCount: number;
}

export type OrganizationUnitPositionRelationScope =
  | { kind: 'organizationUnit'; id: EntityId }
  | { kind: 'position'; id: EntityId };

export async function listOrganizationUnitPositionRelations(
  scope: OrganizationUnitPositionRelationScope,
  page: number = 1,
  pageSize: number = 20,
  search: string = '', signal?: AbortSignal
): Promise<PagedResult<OrganizationUnitPositionRelation>> {
  const cleanSearch = search.trim();
  const isUnitScope = scope.kind === 'organizationUnit';
  const response = await api.post<unknown>('/api/organizationunitpositions/search', {
    filter: {
      operator: 'AND',
      filters: [{
        field: isUnitScope ? 'OrganizationUnitId' : 'PositionId',
        operator: 'EQUAL',
        value: String(scope.id),
      }],
      groups: cleanSearch ? [{
        operator: 'OR',
        filters: isUnitScope
          ? [
              { field: 'Position.Name', operator: 'CONTAINS', value: cleanSearch },
              { field: 'Position.Code', operator: 'CONTAINS', value: cleanSearch },
              { field: 'Position.PositionLaborRoles.LaborRole.Name', operator: 'CONTAINS', value: cleanSearch },
              { field: 'LaborRoleAssignments.LaborRole.Name', operator: 'CONTAINS', value: cleanSearch },
            ]
          : [
              { field: 'OrganizationUnit.Name', operator: 'CONTAINS', value: cleanSearch },
              { field: 'OrganizationUnit.Code', operator: 'CONTAINS', value: cleanSearch },
              { field: 'LaborRoleAssignments.LaborRole.Name', operator: 'CONTAINS', value: cleanSearch },
            ],
        groups: [],
      }] : [],
    },
    pagination: { page, size: pageSize },
    order: [{
      field: isUnitScope ? 'Position.Name' : 'OrganizationUnit.Name',
      direction: 'ASC',
    }],
    fields: [
      'Id', 'OrganizationUnitId', 'PositionId',
      'OrganizationUnit.Id', 'OrganizationUnit.Code', 'OrganizationUnit.Name',
      'Position.Id', 'Position.Code', 'Position.Name',
      'Position.PositionLaborRoles.LaborRoleId', 'Position.PositionLaborRoles.Status',
      'Position.PositionLaborRoles.LaborRole.Id', 'Position.PositionLaborRoles.LaborRole.Code',
      'Position.PositionLaborRoles.LaborRole.Name',
      'LaborRoleAssignments.LaborRoleId', 'LaborRoleAssignments.ValidFrom',
      'LaborRoleAssignments.ValidTo', 'LaborRoleAssignments.Status',
      'LaborRoleAssignments.LaborRole.Id', 'LaborRoleAssignments.LaborRole.Code',
      'LaborRoleAssignments.LaborRole.Name',
    ],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const parsed = organizationUnitPositionRelationSearchResponseSchema.parse(response);

  return {
    items: parsed.records,
    total: parsed.paginationInfo?.recordCount ?? parsed.records.length,
    page: parsed.paginationInfo?.page ?? page,
    pageSize: parsed.paginationInfo?.size ?? pageSize,
  };
}

export async function listOrganizationUnitPositions({
  page,
  pageSize,
  search,
}: ListOrganizationUnitPositionsRequest): Promise<PagedResult<OrganizationUnitPositionDto>> {
  const cleanSearch = search?.trim();
  const response = await api.list<unknown>(
    'organizationunitpositions',
    page,
    pageSize,
    cleanSearch || undefined,
  );

  return {
    items: response.items.map((item) => organizationUnitPositionDtoSchema.parse(item)),
    total: response.total,
    page: response.page,
    pageSize: response.pageSize,
  };
}

export async function listAllOrganizationUnitPositions(): Promise<OrganizationUnitPositionDto[]> {
  return loadReferencePages((page, pageSize) => listOrganizationUnitPositions({ page, pageSize }));
}

export async function searchByOrganizationUnitId(
  organizationUnitId: string,
  page = 1,
  pageSize = 200,
  search = '', signal?: AbortSignal
): Promise<SearchByOrganizationUnitIdResult> {
  const size = Math.min(Math.max(pageSize, 1), 200);
  const cleanSearch = search.trim();
  const response = await api.post<{
    records?: unknown[];
    items?: unknown[];
    paginationInfo?: { recordCount?: number; totalCount?: number };
    totalCount?: number;
    total?: number;
  }>('/api/organizationunitpositions/search', {
    filter: {
      operator: 'AND',
      filters: [
        {
          field: 'OrganizationUnitId',
          operator: 'EQUAL',
          value: organizationUnitId,
        },
      ],
      groups: cleanSearch ? [{
        operator: 'OR',
        filters: [
          { field: 'Position.Name', operator: 'CONTAINS', value: cleanSearch },
          { field: 'Position.Code', operator: 'CONTAINS', value: cleanSearch },
        ],
        groups: [],
      }] : [],
    },
    pagination: {
      page,
      size,
    },
    fields: ['Id', 'OrganizationUnitId', 'PositionId', 'Position.Id', 'Position.Code', 'Position.Name'],
    getPaginationInfo: true,
  }, { signal: signal, query: true });

  const rawList = response.records ?? response.items ?? [];
  const items = rawList.map((item) => searchOrganizationUnitPositionItemSchema.parse(item));
  const totalCount = response.paginationInfo?.recordCount
    ?? response.paginationInfo?.totalCount
    ?? response.totalCount
    ?? response.total
    ?? items.length;

  return { items, totalCount };
}

export async function getOrganizationUnitPosition(
  relationId: string,
): Promise<OrganizationUnitPositionDto> {
  const response = await api.raw<unknown>(`/api/organizationunitpositions/${relationId}`);
  return organizationUnitPositionDtoSchema.parse(response);
}

export async function getContextLaborRoles(relationId: string): Promise<ContextLaborRoleModelDto> {
  const response = await api.raw<unknown>(`/api/organizationunitpositions/${relationId}/laborroles`);
  return contextLaborRoleModelSchema.parse(response);
}

export async function getOrganizationUnitPositionEditorSnapshot(
  organizationUnitId: string, signal?: AbortSignal
): Promise<OrganizationUnitPositionEditorSnapshotDto> {
  const response = await api.raw<unknown>(
    `/api/organizationunitpositions/byorganizationunit/${organizationUnitId}`, { signal: signal }
  );
  return organizationUnitPositionEditorSnapshotSchema.parse(response);
}

export async function createOrganizationUnitPosition(
  payload: CreateOrganizationUnitPositionRequest,
): Promise<CreateOrganizationUnitPositionResponse> {
  const validatedPayload = createOrganizationUnitPositionRequestSchema.parse(payload);
  const response = await api.post<unknown>('/api/organizationunitpositions', validatedPayload);
  return createOrganizationUnitPositionResponseSchema.parse(response);
}

export async function syncContextLaborRoles(
  relationId: string,
  laborRoleIds: string[],
  rowVersion: string,
  operationReason?: string | null,
): Promise<ContextLaborRoleModelDto> {
  if (!rowVersion) throw new Error('Falta la versión original de los Roles contextuales. Vuelva a abrir la edición.');
  const response = await api.raw<unknown>(`/api/organizationunitpositions/${relationId}/laborroles`, {
    method: 'PUT',
    body: JSON.stringify({ laborRoleIds, rowVersion, operationReason }),
  });
  return contextLaborRoleModelSchema.parse(response);
}

export async function bulkCreateOrganizationUnitPositions(
  payload: BulkCreateOrganizationUnitPositionsRequest,
): Promise<BulkCreateOrganizationUnitPositionsResponse> {
  const request = bulkCreateOrganizationUnitPositionsRequestSchema.parse(payload);
  const response = await api.post<unknown>('/api/organizationunitpositions/bulk', request);
  return bulkCreateOrganizationUnitPositionsResponseSchema.parse(response);
}

export async function deleteOrganizationUnitPosition(
  relationId: string,
  operationReason?: string | null,
): Promise<DeleteOrganizationUnitPositionResponse> {
  const response = await api.raw<unknown>(`/api/organizationunitpositions/${relationId}`, {
    method: 'DELETE',
    body: JSON.stringify({ operationReason: operationReason ?? null }),
  });
  return deleteOrganizationUnitPositionResponseSchema.parse(response);
}
