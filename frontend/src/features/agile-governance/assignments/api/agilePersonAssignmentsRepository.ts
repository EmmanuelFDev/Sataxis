import { api, type PagedResult } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  CreatePersonAgileRoleAssignmentPayload,
  PersonAgileRoleAssignmentItem,
} from '@/features/persons/agile/domain/personAgileAssignment.types';
import type { AgileStructureKind } from '../../shared/domain/agileStructureKind';
import type { AgileAssignedPeopleTablePage, AgileAssignedPeopleTableParameters } from '../domain/agileAssignedPeopleTable.types';

export function createAgilePersonAssignment(
  payload: CreatePersonAgileRoleAssignmentPayload,
): Promise<PersonAgileRoleAssignmentItem> {
  return api.post<PersonAgileRoleAssignmentItem>('/api/agile/personroleassignments', payload);
}

export function removeAgilePersonAssignment(
  assignmentId: EntityId,
  rowVersion: string,
  reason: string,
): Promise<void> {
  if (!rowVersion) {
    throw new Error('Vuelva a cargar la asignación antes de solicitar su retiro.');
  }
  const params = new URLSearchParams({ rowVersion });
  if (reason.trim()) params.set('reason', reason.trim());
  return api.raw<void>(
    `/api/agile/personroleassignments/${encodeURIComponent(String(assignmentId))}?${params.toString()}`,
    { method: 'DELETE' },
  );
}

export function getStructureAssignedPeople(
  structureType: AgileStructureKind,
  structureId: EntityId,
  request: AgileAssignedPeopleTableParameters,
  signal?: AbortSignal,
): Promise<AgileAssignedPeopleTablePage> {
  const params = assignmentTableParameters(request);
  params.set('structureType', structureType);
  params.set('structureId', String(structureId));
  return api.raw<AgileAssignedPeopleTablePage>(`/api/agile/personroleassignments/table?${params}`, { signal });
}

export function getAgileRoleAssignedPeople(
  agileRoleId: EntityId,
  request: AgileAssignedPeopleTableParameters,
  signal?: AbortSignal,
): Promise<AgileAssignedPeopleTablePage> {
  const params = assignmentTableParameters(request);
  params.set('agileRoleId', String(agileRoleId));
  return api.raw<AgileAssignedPeopleTablePage>(`/api/agile/personroleassignments/table?${params}`, { signal });
}

function assignmentTableParameters(request: AgileAssignedPeopleTableParameters): URLSearchParams {
  const params = new URLSearchParams({ page: String(request.page), pageSize: String(request.pageSize),
    bucket: request.bucket, sortDir: request.sortDir ?? 'asc' });
  if (request.search.trim()) params.set('search', request.search.trim());
  if (request.sortBy) params.set('sortBy', request.sortBy);
  return params;
}

export function validateAgilePersonAssignmentAvailability(payload: CreatePersonAgileRoleAssignmentPayload, signal?: AbortSignal): Promise<void> {
  return api.raw<void>('/api/agile/personroleassignments/availability', { method: 'POST', body: JSON.stringify(payload), query: true, signal });
}

export async function getOrganizationAgileAssignments(request: {
  organizationScope: import('@/shared/api/organizationScope').OrganizationScope;
  page: number; pageSize: number; search: string;
  sort: import('@/shared/ui/DataTable/SortableHeader').ColumnSort;
  entityId?: EntityId;
}, signal?: AbortSignal): Promise<PagedResult<PersonAgileRoleAssignmentItem>> {
  const params = new URLSearchParams({
    'filter.organizationScopeType': request.organizationScope.type,
    'filter.organizationScopeId': request.organizationScope.id,
    'filter.organizationScopeIncludeDescendants': String(request.organizationScope.includeDescendants ?? true),
    page: String(request.page), pageSize: String(request.pageSize),
    sortBy: request.sort.field, sortDir: request.sort.direction,
  });
  if (request.search.trim()) params.set('search', request.search.trim());
  if (request.entityId) params.set('filter.entityId', request.entityId);
  return api.raw<PagedResult<PersonAgileRoleAssignmentItem>>(`/api/organizationtree/agileassignments?${params}`, { signal });
}
