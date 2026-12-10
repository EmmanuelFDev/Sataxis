import { api, type PagedResult } from '@/services/api';
import type { OrganizationScope } from '@/shared/api/organizationScope';
import type { EntityId } from '@/shared/entityId';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { technicalAccessTablePageSchema, mapTechnicalAccessTablePage,
  organizationTechnicalAccessTablePageSchema, mapOrganizationTechnicalAccessTablePage } from './technicalAccessTableTypes';

export interface TechnicalAccessTableRequest {
  kind: 'technicalRole' | 'technicalPermission';
  page: number; pageSize: number; search: string;
  status: 'All' | 'Active' | 'Inactive'; sort: ColumnSort;
  organizationScope?: OrganizationScope; entityId?: EntityId; source?: string;
  businessApplicationId?: EntityId;
}
export async function getTechnicalAccessTable(request: TechnicalAccessTableRequest, signal?: AbortSignal): Promise<PagedResult<import('./technicalAccessTableTypes').TechnicalAccessTableItem>> {
  const path = request.kind === 'technicalRole' ? 'technicalroles' : 'technicalpermissions';
  const params = new URLSearchParams({ page: String(request.page), pageSize: String(request.pageSize),
    sortBy: request.sort.field, sortDir: request.sort.direction });
  if (request.search.trim()) params.set('search', request.search.trim());
  if (request.organizationScope) {
    params.set('filter.organizationScopeType', request.organizationScope.type);
    params.set('filter.organizationScopeId', request.organizationScope.id);
    params.set('filter.organizationScopeIncludeDescendants', String(request.organizationScope.includeDescendants ?? true));
    if (request.status !== 'All') params.set('filter.status', request.status);
    if (request.entityId) params.set('filter.entityId', request.entityId);
    if (request.source !== undefined) params.set('filter.source', request.source);
    const result = await api.raw<unknown>(`/api/organizationtree/${path}?${params}`, { signal });
    return mapOrganizationTechnicalAccessTablePage(organizationTechnicalAccessTablePageSchema.parse(result));
  }
  params.set('includeInactive', String(request.status !== 'Active'));
  if (request.status !== 'All') params.set('status', request.status);
  if (request.businessApplicationId) params.set('businessApplicationId', request.businessApplicationId);
  const result = await api.raw<unknown>(`/api/technicalaccesscatalog/${path}/table?${params}`, { signal });
  return mapTechnicalAccessTablePage(technicalAccessTablePageSchema.parse(result));
}
