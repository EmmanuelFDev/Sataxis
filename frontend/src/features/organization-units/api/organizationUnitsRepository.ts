import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import type {
  OrganizationUnit,
  SaveOrganizationUnitRequest,
} from './organizationUnitContracts';
import {
  organizationUnitTablePageSchema,
  organizationUnitOptionsPageSchema,
  organizationUnitDeleteResultSchema,
  organizationUnitDtoSchema,
  organizationUnitRelatedSearchResponseSchema,
  organizationUnitSaveResultSchema,
  saveOrganizationUnitRequestSchema,
  type OrganizationUnitDeleteResult,
  type OrganizationUnitRelatedListItem,
  type OrganizationUnitSaveResult,
} from './organizationUnitSchemas';

export type OrganizationUnitListRecord = OrganizationUnitRelatedListItem & {
  typeName: string;
};

interface OrganizationTreeNodeCommand {
  code: string;
  name: string;
  description: string;
  status: string;
  organizationUnitTypeId: EntityId;
  parentId: EntityId | null;
  companyId: EntityId | null;
  responsiblePersonId: EntityId | null;
  positions?: SaveOrganizationUnitRequest['positions'];
  positionVersions?: SaveOrganizationUnitRequest['positionVersions'];
  operationReason?: string | null;
}

function toNodeCommand(request: SaveOrganizationUnitRequest): OrganizationTreeNodeCommand {
  return {
    code: request.code,
    name: request.name,
    description: request.description,
    status: request.status,
    organizationUnitTypeId: request.organizationUnitTypeId,
    parentId: request.parentOrganizationUnitId,
    companyId: request.companyId,
    responsiblePersonId: request.responsiblePersonId,
    operationReason: request.operationReason,
    ...(request.positions === undefined ? {} : { positions: request.positions, positionVersions: request.positionVersions }),
  };
}

export async function listOrgUnits(
  page: number = 1,
  pageSize: number = 50,
  search: string = '', signal?: AbortSignal
): Promise<PagedResult<OrganizationUnit>> {
  return listOrganizationUnitTable({ page, pageSize, search, status: 'all', organizationUnitTypeId: '',
    responsiblePersonId: '', sortBy: 'name', sortDir: 'asc' }, signal);
}

export async function listOrganizationUnitOptions(kind: 'types' | 'parents', page: number, pageSize: number,
  search: string, currentUnitId?: EntityId, selectedId?: EntityId, signal?: AbortSignal) {
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize), search: search.trim() });
  if (currentUnitId) query.set('currentUnitId', currentUnitId);
  if (selectedId) query.set('selectedId', selectedId);
  return organizationUnitOptionsPageSchema.parse(await api.raw<unknown>(`/api/organizationtree/admin/options/${kind}?${query}`, { signal: signal }));
}

export async function listOrganizationUnitTable(parameters: {
  page: number; pageSize: number; search: string; status: 'all' | 'Active' | 'Inactive';
  organizationUnitTypeId: string; responsiblePersonId: string;
  sortBy: string; sortDir: 'asc' | 'desc';
}, signal?: AbortSignal) {
  const query = new URLSearchParams({ page: String(parameters.page), pageSize: String(parameters.pageSize), search: parameters.search.trim(),
    status: parameters.status, organizationUnitTypeId: parameters.organizationUnitTypeId,
    responsiblePersonId: parameters.responsiblePersonId, sortBy: parameters.sortBy, sortDir: parameters.sortDir });
  return organizationUnitTablePageSchema.parse(await api.raw<unknown>(`/api/organizationtree/admin/units/table?${query}`, { signal }));
}

/**
 * Lista paginada de unidades pertenecientes a un Tipo de unidad.
 * La relación y la búsqueda se resuelven en backend; no carga ni filtra el catálogo completo.
 */
export async function listOrgUnitsByType(
  organizationUnitTypeId: EntityId,
  organizationUnitTypeName: string,
  page: number = 1,
  pageSize: number = 20,
  search: string = '', signal?: AbortSignal
): Promise<PagedResult<OrganizationUnitListRecord>> {
  const cleanSearch = search.trim();
  const response = await api.post<unknown>('/api/organizationunits/search', {
    filter: {
      operator: 'AND',
      filters: [{
        field: 'OrganizationUnitTypeId',
        operator: 'EQUAL',
        value: String(organizationUnitTypeId),
      }],
      groups: cleanSearch ? [{
        operator: 'OR',
        filters: [
          { field: 'Name', operator: 'CONTAINS', value: cleanSearch },
          { field: 'Code', operator: 'CONTAINS', value: cleanSearch },
          { field: 'Description', operator: 'CONTAINS', value: cleanSearch },
        ],
        groups: [],
      }] : [],
    },
    pagination: { page, size: pageSize },
    order: [
      { field: 'Name', direction: 'ASC' },
      { field: 'Code', direction: 'ASC' },
    ],
    fields: ['Id', 'Code', 'Name', 'OrganizationUnitTypeId', 'Status', 'Description'],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const parsed = organizationUnitRelatedSearchResponseSchema.parse(response);

  return {
    items: parsed.records.map((unit) => ({ ...unit, typeName: organizationUnitTypeName })),
    total: parsed.paginationInfo?.recordCount ?? parsed.records.length,
    page: parsed.paginationInfo?.page ?? page,
    pageSize: parsed.paginationInfo?.size ?? pageSize,
  };
}

/**
 * Lista paginada de las unidades hijas directas de una Unidad organizativa.
 * La relación y la búsqueda se resuelven en backend; no incluye descendientes indirectos.
 */
export async function listChildOrgUnits(
  parentOrganizationUnitId: EntityId,
  page: number = 1,
  pageSize: number = 20,
  search: string = '', signal?: AbortSignal
): Promise<PagedResult<OrganizationUnitListRecord>> {
  const cleanSearch = search.trim();
  const response = await api.post<unknown>('/api/organizationunits/search', {
    filter: {
      operator: 'AND',
      filters: [{
        field: 'ParentOrganizationUnitId',
        operator: 'EQUAL',
        value: String(parentOrganizationUnitId),
      }],
      groups: cleanSearch ? [{
        operator: 'OR',
        filters: [
          { field: 'Name', operator: 'CONTAINS', value: cleanSearch },
          { field: 'Code', operator: 'CONTAINS', value: cleanSearch },
          { field: 'Description', operator: 'CONTAINS', value: cleanSearch },
        ],
        groups: [],
      }] : [],
    },
    pagination: { page, size: pageSize },
    order: [
      { field: 'Name', direction: 'ASC' },
      { field: 'Code', direction: 'ASC' },
    ],
    fields: ['Id', 'Code', 'Name', 'OrganizationUnitTypeId', 'Status', 'Description'],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const parsed = organizationUnitRelatedSearchResponseSchema.parse(response);

  return {
    items: parsed.records.map((unit) => ({ ...unit, typeName: 'Unidad organizativa' })),
    total: parsed.paginationInfo?.recordCount ?? parsed.records.length,
    page: parsed.paginationInfo?.page ?? page,
    pageSize: parsed.paginationInfo?.size ?? pageSize,
  };
}

export async function getOrganizationUnit(id: EntityId, signal?: AbortSignal): Promise<OrganizationUnit> {
  const response = await api.raw<unknown>(`/api/organizationtree/admin/nodes/unit/${id}`, { signal: signal });
  return organizationUnitDtoSchema.parse(response);
}

export function loadOrganizationUnitRecords(
  ids: readonly string[],
): Promise<readonly OrganizationUnit[]> {
  return Promise.all(ids.map(item => getOrganizationUnit(item)));
}

export async function createOrganizationUnit(
  request: SaveOrganizationUnitRequest,
): Promise<OrganizationUnitSaveResult> {
  const payload = saveOrganizationUnitRequestSchema.parse(request);
  const response = await api.post<unknown>('/api/organizationtree/admin/nodes', toNodeCommand(payload));
  return organizationUnitSaveResultSchema.parse(response);
}

export async function updateOrganizationUnit(
  id: EntityId,
  original: OrganizationUnit,
  request: SaveOrganizationUnitRequest,
): Promise<OrganizationUnitSaveResult> {
  const patch = organizationUnitPatch(original, request);
  if (!patch) return { saved: true, type: 'unit', id, reconciliationTaskId: null };
  const response = await api.raw<unknown>(
    `/api/organizationtree/admin/nodes/unit/${id}`,
    { method: 'PATCH', body: JSON.stringify(patch) },
  );
  return organizationUnitSaveResultSchema.parse(response);
}

function organizationUnitPatch(original: OrganizationUnit, request: SaveOrganizationUnitRequest) {
  const payload = saveOrganizationUnitRequestSchema.parse(request);
  return buildPartialUpdate(toNodeCommand(saveOrganizationUnitRequestSchema.parse(original)), toNodeCommand(payload), original.rowVersion, payload.operationReason);
}

export function previewOrganizationUnitCreation(request: SaveOrganizationUnitRequest) {
  return api.post<ApprovalPreview>('/api/organizationtree/admin/nodes/approval-preview',
    toNodeCommand(saveOrganizationUnitRequestSchema.parse(request)), { query: true });
}

export function previewOrganizationUnitUpdate(original: OrganizationUnit, request: SaveOrganizationUnitRequest) {
  const patch = organizationUnitPatch(original, request);
  return patch ? api.post<ApprovalPreview>(`/api/organizationtree/admin/nodes/unit/${original.id}/approval-preview`, patch, { query: true })
    : Promise.resolve<ApprovalPreview>({ flows: [] });
}

export async function deleteOrganizationUnit(id: EntityId, operationReason: string | null): Promise<OrganizationUnitDeleteResult> {
  const response = await api.raw<unknown>(`/api/organizationunits/${id}`, { method: 'DELETE', body: JSON.stringify({ operationReason }) });
  return organizationUnitDeleteResultSchema.parse(response);
}
