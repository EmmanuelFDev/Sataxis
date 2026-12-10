import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';
import type { OrganizationUnitTypeItem, OrganizationUnitTypeFormState } from '../types/organizationUnitType.types';

function editable(value: OrganizationUnitTypeFormState) {
  return { code: value.code, name: value.name, description: value.description, companyId: value.companyId ?? null, status: value.status };
}

export async function updateOrganizationUnitType(original: OrganizationUnitTypeItem, values: OrganizationUnitTypeFormState) {
  const request = buildPartialUpdate(editable(original), editable(values), original.rowVersion, values.operationReason?.trim() || null);
  return request ? api.raw<OrganizationUnitTypeItem>(`/api/organizationunittypes/${original.id}`, { method: 'PATCH', body: JSON.stringify(request) }) : original;
}

export async function updateOrganizationUnitTypeStatus(original: OrganizationUnitTypeItem, status: OrganizationUnitTypeItem['status'], operationReason: string | null) {
  const request = buildPartialUpdate({ status: original.status }, { status }, original.rowVersion, operationReason);
  return request ? api.raw<OrganizationUnitTypeItem>(`/api/organizationunittypes/${original.id}`, { method: 'PATCH', body: JSON.stringify(request) }) : original;
}
