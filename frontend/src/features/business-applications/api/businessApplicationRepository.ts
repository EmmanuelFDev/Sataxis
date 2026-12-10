import type { ApplicationConnectorCatalogItem, ApplicationConnectorLink } from '../domain/applicationConnectorConfiguration';
import { loadReferencePages } from '@/services/loadReferencePages';
import { api, type PagedResult } from '../../../services/api';
import type { AnyRecord } from '../../../utils/display';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import type { ApplicationRecord } from '../domain/businessApplicationTypes';

export type ApplicationCatalogStatusFilter = 'all' | 'active' | 'inactive';

export interface LoadApplicationCatalogParams {
  page: number;
  pageSize: number;
  search: string;
  statusFilter: ApplicationCatalogStatusFilter;
  businessProcessId: string;
  sort?: ColumnSort | null;
}

export async function loadApplicationCatalog(
  { page, pageSize, search, statusFilter, businessProcessId, sort }: LoadApplicationCatalogParams, signal?: AbortSignal
) {
  const status = statusFilter === 'active'
    ? 'Active'
    : statusFilter === 'inactive'
      ? 'Inactive'
      : undefined;

  const apps = await api.list<ApplicationRecord>('applications', page, pageSize, search.trim() || undefined, {
    sortBy: sort?.field ?? 'name',
    sortDir: sort?.direction ?? 'asc',
    filters: {
      status,
      businessProcessId: businessProcessId || undefined,
    },
  }, signal);
  return {
    applications: apps.items,
    total: apps.total,
    page: apps.page,
  };
}

export function loadBusinessApplicationRecords(
  applicationIds: readonly string[],
): Promise<readonly ApplicationRecord[]> {
  return Promise.all(applicationIds.map(applicationId =>
    api.get<ApplicationRecord>('applications', applicationId)));
}

export async function loadConnectorCatalog() {
  return loadReferencePages((page, pageSize) => api.raw<PagedResult<ApplicationConnectorCatalogItem>>(`/api/connectors/operationallist?page=${page}&pageSize=${pageSize}`));
}

export async function loadApplicationOwnerPeople(application: AnyRecord, signal?: AbortSignal): Promise<Pick<AppDetail, 'persons'>> {
  const ids = [application.functionalOwnerPersonId, application.technicalOwnerPersonId]
    .filter((id): id is string => typeof id === 'string' && id.length > 0);
  const persons = await Promise.all([...new Set(ids)].map(async id => {
    try {
      return await api.get<AnyRecord>('persons', id, signal);
    } catch (error) {
      if (error && typeof error === 'object' && 'status' in error && error.status === 404) return null;
      throw error;
    }
  }));
  return { persons: persons.filter((person): person is AnyRecord => person !== null) };
}

export async function loadApplicationConnectorLinks(application: AnyRecord, signal?: AbortSignal): Promise<Pick<AppDetail, 'links'>> {
  const businessApplicationId = application.id;
  if (!businessApplicationId) return { links: [] };
  return {
    links: await api.raw<ApplicationConnectorLink[]>(`/api/applications/${businessApplicationId}/connectors`, { signal }),
  };
}

export async function loadApplicationAccessModel(application: AnyRecord, signal?: AbortSignal): Promise<Pick<AppDetail, 'technicalRoles' | 'technicalPermissions' | 'technicalRolePermissions'>> {
  const businessApplicationId = application.id;
  if (!businessApplicationId) return { technicalRoles: [], technicalPermissions: [], technicalRolePermissions: [] };
  const model = await api.raw<{ technicalRoles: AnyRecord[]; technicalPermissions: AnyRecord[] }>(
    `/api/technicalaccessmodels/applications/${businessApplicationId}`,
    { signal },
  );
  const technicalRolePermissions = model.technicalPermissions.flatMap(permission => {
    const technicalPermissionId = permission.id;
    const technicalRoleIds = permission.technicalRoleIds;
    if (!technicalPermissionId || !Array.isArray(technicalRoleIds)) return [];
    return technicalRoleIds.map(technicalRoleId => ({
      technicalRoleId: String(technicalRoleId),
      technicalPermissionId,
    }));
  });
  return {
    technicalRoles: model.technicalRoles,
    technicalPermissions: model.technicalPermissions,
    technicalRolePermissions,
  };
}

export async function loadApplicationRoleHierarchy(technicalRoles: AnyRecord[]): Promise<Pick<AppDetail, 'technicalRoleCompositions'>> {
  return {
    technicalRoleCompositions: technicalRoles.flatMap(role => {
      const receivingTechnicalRoleId = role.id;
      const relations = role.roleRelations;
      if (!receivingTechnicalRoleId || !Array.isArray(relations)) return [];
      return relations.map(relation => ({
        ...relation,
        receivingTechnicalRoleId,
        contributingTechnicalRoleId: relation.contributingTechnicalRoleId,
      }));
    }),
  };
}
