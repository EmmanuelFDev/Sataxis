import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  AgileExpirationSourceOption,
  AgileExpirationSourceType,
} from '../agileExpirationPolicyTypes';

interface NamedCatalogItemDto {
  id: EntityId;
  code: string;
  name: string;
  status: string;
}

interface RoleConfigurationCatalogItemDto {
  id: EntityId;
  agileRoleCode: string;
  agileRoleName: string;
  structureType: string;
  structureName: string;
  status: string;
}

interface PersonAssignmentCatalogItemDto {
  id: EntityId;
  personName: string;
  employeeNumber: string;
  email: string;
  agileRoleName: string;
  structureName: string;
  status: string;
}

export interface AgileExpirationSourceListRequest {
  sourceType: AgileExpirationSourceType;
  search: string;
  page: number;
  pageSize: number;
  signal?: AbortSignal;
}

function pagedOptions<T>(
  page: PagedResult<T>,
  mapItem: (item: T) => AgileExpirationSourceOption,
): PagedResult<AgileExpirationSourceOption> {
  return { ...page, items: page.items.map(mapItem) };
}

function url(resource: string, request: AgileExpirationSourceListRequest): string {
  const params = new URLSearchParams({
    search: request.search,
    page: String(request.page),
    pageSize: String(request.pageSize),
  });
  return `/api/agile/${resource}?${params.toString()}`;
}

export async function listAgileExpirationSources(
  request: AgileExpirationSourceListRequest,
): Promise<PagedResult<AgileExpirationSourceOption>> {
  const options = { signal: request.signal };
  switch (request.sourceType) {
    case 'AgileTribe':
    case 'AgileSquad': {
      const resource = request.sourceType === 'AgileTribe' ? 'tribes' : 'squads';
      const page = await api.raw<PagedResult<NamedCatalogItemDto>>(url(resource, request), { ...options, signal: request.signal });
      return pagedOptions(page, item => ({
        id: item.id,
        name: item.name,
        detail: item.code,
        status: item.status,
      }));
    }
    case 'AgileRole': {
      const page = await api.raw<PagedResult<NamedCatalogItemDto>>(url('roles', request), { ...options, signal: request.signal });
      return pagedOptions(page, item => ({
        id: item.id,
        name: item.name,
        detail: item.code,
        status: item.status,
      }));
    }
    case 'AgileStructureRoleConfiguration': {
      const page = await api.raw<PagedResult<RoleConfigurationCatalogItemDto>>(
        url('structureroleconfigurations', request),
        { ...options, signal: request.signal },
      );
      return pagedOptions(page, item => ({
        id: item.id,
        name: `${item.agileRoleName} en ${item.structureType} ${item.structureName}`,
        detail: item.agileRoleCode,
        status: item.status,
      }));
    }
    case 'PersonAgileRoleAssignment': {
      const page = await api.raw<PagedResult<PersonAssignmentCatalogItemDto>>(
        url('personroleassignments', request),
        { ...options, signal: request.signal },
      );
      return pagedOptions(page, item => ({
        id: item.id,
        name: `${item.personName} · ${item.agileRoleName} en ${item.structureName}`,
        detail: item.employeeNumber || item.email,
        status: item.status,
      }));
    }
  }
}
