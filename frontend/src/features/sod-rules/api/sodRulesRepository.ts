import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { EntityId } from '@/shared/entityId';
import { api } from '@/services/api';
import { z } from 'zod';
import {
  governedEntityStateSchema,
  type GovernedEntityState,
} from '@/shared/governed-operations/governedEntityState';
import { sodRuleDraftFrom, sodRulePayload } from '../domain/sodRuleModel';
import type { SoDRuleStatusFilter } from '../domain/sodRuleModel';
import type { SaveSoDRuleRequest, SoDRule, SoDRuleTableRow } from './sodRuleContracts';

interface ListRequest {
  ids?: readonly string[];
  page: number;
  pageSize: number;
  search?: string;
  sortBy: string;
  sortDir: 'asc' | 'desc';
  status: SoDRuleStatusFilter;
}

interface DynamicSoDRuleSearchResponse {
  records?: SoDRuleTableRow[];
  items?: SoDRuleTableRow[];
  paginationInfo?: { recordCount?: number; totalCount?: number };
  totalCount?: number;
  total?: number;
}

const SORT_FIELDS: Record<string, string> = {
  code: 'Code',
  name: 'Name',
  technicalPlatform: 'TechnicalPlatformId',
  severity: 'Severity',
  status: 'Status',
  validFrom: 'ValidFrom',
  validTo: 'ValidTo',
  createdAt: 'CreatedAt',
  updatedAt: 'UpdatedAt',
};

export async function listSoDRules(request: ListRequest, signal?: AbortSignal) {
  const search = request.search?.trim();
  const statusFilters = request.status === 'All' ? [] : [
    { field: 'Status', operator: 'EQUAL', value: request.status },
  ];
  const filters = [
    ...statusFilters,
    ...(request.ids ? [{ field: 'Id', operator: 'IN', value: request.ids }] : []),
  ];
  const searchGroups = search ? [{
    operator: 'OR',
    filters: [
      { field: 'Code', operator: 'CONTAINS', value: search },
      { field: 'Name', operator: 'CONTAINS', value: search },
      { field: 'Description', operator: 'CONTAINS', value: search },
    ],
    groups: [],
  }] : [];
  const filter = filters.length > 0 || searchGroups.length > 0
    ? { operator: 'AND', filters, groups: searchGroups }
    : undefined;
  const response = await api.post<DynamicSoDRuleSearchResponse>('/api/sodrules/search', {
    ...(filter ? { filter } : {}),
    pagination: { page: request.page, size: request.pageSize },
    order: [{
      field: SORT_FIELDS[request.sortBy] ?? 'Name',
      direction: request.sortDir.toUpperCase(),
    }],
    fields: [
      '*',
      'BusinessApplication.Id', 'BusinessApplication.Code', 'BusinessApplication.Name',
      'TechnicalPlatform.Id', 'TechnicalPlatform.Code', 'TechnicalPlatform.Name',
      'FirstTechnicalRole.Id', 'FirstTechnicalRole.Code', 'FirstTechnicalRole.Name',
      'FirstTechnicalPermission.Id', 'FirstTechnicalPermission.Code', 'FirstTechnicalPermission.Name',
      'SecondTechnicalRole.Id', 'SecondTechnicalRole.Code', 'SecondTechnicalRole.Name',
      'SecondTechnicalPermission.Id', 'SecondTechnicalPermission.Code', 'SecondTechnicalPermission.Name',
    ],
    getPaginationInfo: true,
  }, { signal: signal, query: true });
  const items = response.records ?? response.items ?? [];
  const total = response.paginationInfo?.recordCount
    ?? response.paginationInfo?.totalCount
    ?? response.totalCount
    ?? response.total
    ?? items.length;
  return { items, total, page: request.page, pageSize: request.pageSize };
}

export async function getSoDRuleGovernedStates(): Promise<GovernedEntityState[]> {
  const response = await api.raw<unknown>('/api/sodrules/governedstates');
  return z.array(governedEntityStateSchema).parse(response);
}

export const getSoDRule = (id: EntityId, signal?: AbortSignal) => api.get<SoDRule>('sodrules', id, signal);
export const createSoDRule = (body: SaveSoDRuleRequest) => api.create<SoDRule>('sodrules', body);
export const deleteSoDRule = (id: EntityId, operationReason: string | null) => api.raw(`/api/sodrules/${id}`, {
  method: 'DELETE', body: JSON.stringify({ operationReason }),
});

export type EditSoDRuleRequest = Omit<SaveSoDRuleRequest, 'suggestedBySecurityMatrixVersionId'>;
export function sodRuleEditable(row: SoDRule): EditSoDRuleRequest {
  const { suggestedBySecurityMatrixVersionId: _evidence, ...editable } = sodRulePayload(sodRuleDraftFrom(row));
  return { ...editable, validFrom: row.validFrom ?? null, validTo: row.validTo ?? null };
}
export async function updateSoDRule(original: SoDRule, changes: Partial<EditSoDRuleRequest>, operationReason: string | null = null) {
  const before = sodRuleEditable(original);
  const patch = buildPartialUpdate(before, { ...before, ...changes }, original.rowVersion, operationReason);
  if (!patch) return original;
  return api.raw<SoDRule>(`/api/sodrules/${original.id}`, { method: 'PATCH', body: JSON.stringify(patch) });
}
