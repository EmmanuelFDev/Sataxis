import { api } from '@/services/api';
import type { OrganizationUnitTypeItem } from '../types/organizationUnitType.types';

export function listOrgUnitTypes(page: number = 1, pageSize: number = 50, search: string = '', signal?: AbortSignal) {
  return api.list<OrganizationUnitTypeItem>('organizationunittypes', page, pageSize, search, {
    sortBy: 'name',
    sortDir: 'asc',
  }, signal);
}

export function getOrganizationUnitType(id: string): Promise<OrganizationUnitTypeItem> {
  return api.get<OrganizationUnitTypeItem>('organizationunittypes', id);
}

export function loadOrganizationUnitTypeRecords(
  ids: readonly string[],
): Promise<readonly OrganizationUnitTypeItem[]> {
  return Promise.all(ids.map(getOrganizationUnitType));
}
